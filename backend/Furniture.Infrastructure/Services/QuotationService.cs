using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Domain.Quotations;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Quotations (estimates).
///
/// Each line's Sq. Ft. and Amount are calculated here with <see cref="QuotationMath"/>; numbers sent
/// by the browser are never trusted. A quotation does not touch the khata or stock, so it can be
/// edited: editing replaces all its lines and recalculates the total. Every create/edit is audited.
/// </summary>
public sealed class QuotationService(
    AppDbContext db,
    DocumentNumberGenerator numbers,
    IAuditLogger audit,
    TimeProvider clock) : IQuotationService
{
    private const string AuditEntity = "Quotation";

    public async Task<PagedResult<QuotationListItem>> ListAsync(QuotationListQuery query, CancellationToken cancellationToken)
    {
        var quotations = db.Quotations.AsNoTracking();

        if (query.From is { } from)
        {
            quotations = quotations.Where(q => q.QuotationDate >= from);
        }
        if (query.To is { } to)
        {
            quotations = quotations.Where(q => q.QuotationDate <= to);
        }

        var term = TextInput.CleanLine(query.Search);
        if (term is not null)
        {
            // Parameterised LIKE (EF Core escapes wildcards): injection-safe.
            quotations = query.SearchIn switch
            {
                QuotationSearchField.Number => quotations.Where(q => q.QuotationNumber.Contains(term)),
                QuotationSearchField.Party => quotations.Where(q => q.ToName.Contains(term)),
                QuotationSearchField.Address => quotations.Where(q => q.ToAddress != null && q.ToAddress.Contains(term)),
                _ => quotations.Where(q =>
                    q.QuotationNumber.Contains(term) || q.ToName.Contains(term) ||
                    (q.ToAddress != null && q.ToAddress.Contains(term))),
            };
        }

        var totalCount = await quotations.CountAsync(cancellationToken);

        var desc = query.SortDirection == SortDirection.Desc;
        quotations = query.SortBy switch
        {
            QuotationSortBy.QuotationNumber => desc
                ? quotations.OrderByDescending(q => q.QuotationNumber)
                : quotations.OrderBy(q => q.QuotationNumber),
            QuotationSortBy.Total => desc
                ? quotations.OrderByDescending(q => q.GrandTotal).ThenByDescending(q => q.QuotationNumber)
                : quotations.OrderBy(q => q.GrandTotal).ThenBy(q => q.QuotationNumber),
            QuotationSortBy.ToName => desc
                ? quotations.OrderByDescending(q => q.ToName).ThenByDescending(q => q.QuotationNumber)
                : quotations.OrderBy(q => q.ToName).ThenBy(q => q.QuotationNumber),
            _ => desc
                ? quotations.OrderByDescending(q => q.QuotationDate).ThenByDescending(q => q.QuotationNumber)
                : quotations.OrderBy(q => q.QuotationDate).ThenBy(q => q.QuotationNumber)
        };

        var page = await quotations
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(q => new QuotationListItem(q.Id, q.QuotationNumber, q.QuotationDate, q.ToName, q.ToAddress,
                q.Lines.Count, q.GrandTotal,
                db.Sales.Where(s => s.QuotationId == q.Id && s.Status == SaleStatus.Active)
                    .Select(s => s.InvoiceNumber).FirstOrDefault()))
            .ToListAsync(cancellationToken);

        return new PagedResult<QuotationListItem>(page, query.Page, query.PageSize, totalCount);
    }

    public Task<QuotationResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        BuildResponseAsync(id, cancellationToken);

    public async Task<QuotationResponse> CreateAsync(SaveQuotationRequest request, CancellationToken cancellationToken)
    {
        var lines = Calculate(request);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var quotation = new Quotation
        {
            QuotationNumber = await numbers.NextAsync(DocumentType.Quotation, cancellationToken)
        };
        Apply(quotation, request, lines);
        db.Quotations.Add(quotation);

        audit.Add("Quotation.Created", AuditEntity, quotation.Id.ToString(), Describe(quotation));

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(quotation.Id, cancellationToken);
    }

    public async Task<QuotationResponse> UpdateAsync(Guid id, SaveQuotationRequest request, CancellationToken cancellationToken)
    {
        var lines = Calculate(request);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var quotation = await db.Quotations
            .Include(q => q.Lines)
            .SingleOrDefaultAsync(q => q.Id == id, cancellationToken)
            ?? throw new NotFoundException("Quotation not found.");

        // An invoiced quotation is a record of what was billed: it stays as it was.
        var invoiceNumber = await db.Sales.AsNoTracking()
            .Where(s => s.QuotationId == id && s.Status == SaleStatus.Active)
            .Select(s => s.InvoiceNumber)
            .FirstOrDefaultAsync(cancellationToken);
        if (invoiceNumber is not null)
        {
            throw new ConflictException(
                $"Quotation {quotation.QuotationNumber} is already invoiced as {invoiceNumber}, so it cannot be changed. " +
                "Cancel that invoice first if the quotation must change.")
            {
                Code = ErrorCodes.AlreadyInvoiced
            };
        }

        var before = Describe(quotation);

        // Remove the old lines first and save, so the new lines can reuse line numbers 1, 2, 3…
        // (the (QuotationId, LineNumber) unique index would otherwise clash). Both saves are in
        // the same transaction, so nobody ever sees a quotation without lines.
        db.QuotationLines.RemoveRange(quotation.Lines);
        await db.SaveChangesAsync(cancellationToken);
        quotation.Lines.Clear();

        Apply(quotation, request, lines);
        quotation.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime; // also stamped by the interceptor

        audit.Add("Quotation.Updated", AuditEntity, quotation.Id.ToString(), $"Before: {before} After: {Describe(quotation)}");

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(id, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Server-side calculation of every line. Throws 400 if the total is out of range.</summary>
    private static List<QuotationLine> Calculate(SaveQuotationRequest request)
    {
        var lines = new List<QuotationLine>();
        var errors = new Dictionary<string, string[]>();
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var l = request.Lines[i];
            var sqFt = QuotationMath.SqFt(l.LengthInch, l.WidthInch, l.DepthInch, l.Nangs);
            var amount = QuotationMath.Amount(sqFt, l.Rate);
            if (sqFt <= 0)
            {
                errors[$"lines[{i}].lengthInch"] = ["This size is too small: Sq. Ft. comes to 0.00."];
                continue;
            }
            if (amount > ItemRules.MaxPrice)
            {
                errors[$"lines[{i}].rate"] = [$"The amount for this line cannot be more than {Rupees.Format(ItemRules.MaxPrice)}."];
                continue;
            }
            lines.Add(new QuotationLine
            {
                LineNumber = i + 1,
                Description = TextInput.CleanLine(l.Description)!,
                LengthInch = l.LengthInch,
                WidthInch = l.WidthInch,
                DepthInch = l.DepthInch,
                Nangs = l.Nangs,
                SqFt = sqFt,
                Rate = l.Rate,
                Amount = amount
            });
        }
        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }
        if (lines.Sum(x => x.Amount) > ItemRules.MaxPrice)
        {
            throw new RequestValidationException("lines",
                $"The quotation total cannot be more than {Rupees.Format(ItemRules.MaxPrice)}.");
        }
        return lines;
    }

    private void Apply(Quotation quotation, SaveQuotationRequest request, List<QuotationLine> lines)
    {
        quotation.QuotationDate = request.QuotationDate ?? BusinessDate.Today(clock);
        quotation.ToName = TextInput.CleanLine(request.ToName)!;
        quotation.ToAddress = TextInput.CleanMultiline(request.ToAddress);
        quotation.ToPhone = PhoneNumber.TryNormalize(request.ToPhone, out var phone) ? phone : null;
        quotation.Terms = TextInput.CleanMultiline(request.Terms) ?? QuotationRules.DefaultTerms;
        quotation.GrandTotal = lines.Sum(l => l.Amount);
        foreach (var line in lines)
        {
            quotation.Lines.Add(line);
        }
    }

    private static string Describe(Quotation q) =>
        $"Quotation {q.QuotationNumber} to '{q.ToName}' dated {q.QuotationDate:yyyy-MM-dd}: " +
        $"{q.Lines.Count} line(s), total {Rupees.Format(q.GrandTotal)}.";

    private async Task<QuotationResponse> BuildResponseAsync(Guid id, CancellationToken cancellationToken)
    {
        var q = await db.Quotations.AsNoTracking()
            .Include(x => x.Lines)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new NotFoundException("Quotation not found.");

        var userIds = new[] { q.CreatedByUserId, q.UpdatedByUserId }
            .Where(u => u.HasValue).Select(u => u!.Value).Distinct().ToList();
        var userNames = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName })
            .ToDictionaryAsync(u => u.Id, u => u.UserName, cancellationToken);
        string? NameOf(Guid? userId) => userId is { } uid ? userNames.GetValueOrDefault(uid) : null;

        var lines = q.Lines.OrderBy(l => l.LineNumber).Select(l => new QuotationLineResponse(
            l.LineNumber, l.Description, l.LengthInch, l.WidthInch, l.DepthInch, l.Nangs, l.SqFt, l.Rate, l.Amount)).ToList();

        var invoice = await db.Sales.AsNoTracking()
            .Where(s => s.QuotationId == id && s.Status == SaleStatus.Active)
            .Select(s => new QuotationInvoice(s.Id, s.InvoiceNumber))
            .FirstOrDefaultAsync(cancellationToken);

        return new QuotationResponse(q.Id, q.QuotationNumber, q.QuotationDate, q.ToName, q.ToAddress, q.ToPhone,
            lines, q.GrandTotal, q.Terms, q.CreatedAtUtc, NameOf(q.CreatedByUserId), q.UpdatedAtUtc, NameOf(q.UpdatedByUserId),
            invoice);
    }
}
