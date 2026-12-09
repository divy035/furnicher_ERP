using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Ledger;
using Furniture.Application.Interfaces;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Domain.Ledger;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Customer khata: reading it (with running balance and filters), and the two ways to correct
/// it — adjustments and reversals — both Admin-only with a mandatory reason.
///
/// A customer's entries are loaded and the running balance is calculated in memory with
/// <see cref="LedgerMath"/>, the same rules used everywhere else. A small business khata has
/// at most a few thousand rows per customer, so this stays fast and keeps the maths in one place.
/// </summary>
public sealed class LedgerService(
    AppDbContext db,
    DocumentNumberGenerator numbers,
    IAuditLogger audit,
    TimeProvider clock) : ILedgerService
{
    private const string AuditEntity = "Customer";

    // ---------------------------------------------------------------- read

    public async Task<CustomerLedgerResponse> GetLedgerAsync(Guid customerId, LedgerQuery query,
        CancellationToken cancellationToken)
    {
        var customer = await LoadCustomerAsync(customerId, cancellationToken);
        var entries = await LoadEntriesAsync(customerId, cancellationToken);
        var rows = await BuildRowsAsync(entries, customer.IsActive, cancellationToken);

        var from = query.From;
        var to = query.To;
        var types = query.Types is { Count: > 0 } ? query.Types.ToHashSet() : null;

        var broughtForward = from is null ? 0m : LedgerMath.Balance(entries.Where(e => e.EntryDate < from));
        var closing = to is null ? LedgerMath.Balance(entries) : LedgerMath.Balance(entries.Where(e => e.EntryDate <= to));

        var shown = rows
            .Where(r => (from is null || r.EntryDate >= from) &&
                        (to is null || r.EntryDate <= to) &&
                        (types is null || types.Contains(r.EntryType)))
            .ToList();

        var period = new LedgerPeriod(
            from, to, broughtForward,
            shown.Sum(r => r.Debit), shown.Sum(r => r.Credit),
            closing, CustomerBalanceSummary.StatusOf(closing));

        var page = shown.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList();

        return new CustomerLedgerResponse(
            customer,
            Summarize(entries),
            period,
            new PagedResult<LedgerEntryResponse>(page, query.Page, query.PageSize, shown.Count));
    }

    public async Task<CustomerBalanceResponse> GetBalanceAsync(Guid customerId, DateOnly? asOf,
        CancellationToken cancellationToken)
    {
        var customer = await LoadCustomerAsync(customerId, cancellationToken);
        var entries = await LoadEntriesAsync(customerId, cancellationToken);
        if (asOf is not null)
        {
            entries = entries.Where(e => e.EntryDate <= asOf).ToList();
        }
        return new CustomerBalanceResponse(customer.Id, customer.Code, asOf, Summarize(entries));
    }

    // ---------------------------------------------------------------- corrections

    public async Task<LedgerEntryResponse> AddAdjustmentAsync(Guid customerId, AdjustmentRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var customer = await FindActiveCustomerAsync(customerId, cancellationToken);
        var reason = TextInput.CleanLine(request.Reason)!;
        var increase = request.Direction == AdjustmentDirection.IncreaseDue;

        var entry = new LedgerEntry
        {
            CustomerId = customer.Id,
            EntryDate = request.EntryDate!.Value,
            EntryType = LedgerEntryType.Adjustment,
            Debit = increase ? request.Amount : 0m,   // customer owes more
            Credit = increase ? 0m : request.Amount,  // customer owes less
            Description = $"Adjustment ({(increase ? "due increased" : "due reduced")}): {reason}",
            ReferenceNumber = await numbers.NextAsync(DocumentType.LedgerAdjustment, cancellationToken),
            Reason = reason
        };
        db.LedgerEntries.Add(entry);
        audit.Add("Ledger.AdjustmentAdded", AuditEntity, customer.Id.ToString(),
            $"{entry.ReferenceNumber} for {customer.Code}: {Rupees.Format(request.Amount)} " +
            $"{(increase ? "added to" : "taken off")} the due amount, dated {entry.EntryDate:yyyy-MM-dd}. " +
            $"Reason: {reason} (ledger entry {entry.Id}).");

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetEntryAsync(customer, entry.Id, cancellationToken);
    }

    public async Task<LedgerEntryResponse> ReverseEntryAsync(Guid customerId, Guid entryId, ReverseEntryRequest request,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var customer = await FindActiveCustomerAsync(customerId, cancellationToken);
        var original = await db.LedgerEntries
            .SingleOrDefaultAsync(e => e.Id == entryId && e.CustomerId == customerId, cancellationToken)
            ?? throw new NotFoundException("Ledger entry not found for this customer.");

        if (original.ReversesEntryId is not null)
        {
            throw new BusinessRuleException(
                "This entry is itself a reversal and cannot be reversed again. Add an adjustment instead.");
        }
        if (original.EntryType == LedgerEntryType.Sale)
        {
            throw new BusinessRuleException(
                "A sale is undone by cancelling its invoice (Sales), so the invoice and stock are corrected too.");
        }
        if (original.EntryType == LedgerEntryType.Payment)
        {
            throw new BusinessRuleException(
                "A payment is undone by reversing the payment (Payments), so the receipt is marked reversed too.");
        }
        if (await db.LedgerEntries.AnyAsync(e => e.ReversesEntryId == original.Id, cancellationToken))
        {
            throw AlreadyReversed(original);
        }

        var reversalDate = request.ReversalDate ?? BusinessDate.Today(clock);
        if (reversalDate < original.EntryDate)
        {
            throw new RequestValidationException("reversalDate",
                $"Reversal date cannot be before the original entry's date ({original.EntryDate:dd-MM-yyyy}).");
        }

        var reason = TextInput.CleanLine(request.Reason)!;
        var reversal = LedgerPoster.CreateReversal(original, reversalDate, reason);
        db.LedgerEntries.Add(reversal);
        audit.Add("Ledger.EntryReversed", AuditEntity, customer.Id.ToString(),
            $"{original.EntryType} entry {original.ReferenceNumber ?? "#" + original.EntryNumber} of {customer.Code} " +
            $"({Rupees.Format(original.Debit + original.Credit)}) reversed on {reversalDate:yyyy-MM-dd}. " +
            $"Reason: {reason} (original {original.Id}, reversal {reversal.Id}).");

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(LedgerPoster.ReversalUniqueIndex))
        {
            throw AlreadyReversed(original); // someone reversed it at the same moment
        }
        await transaction.CommitAsync(cancellationToken);

        return await GetEntryAsync(customer, reversal.Id, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<LedgerCustomer> LoadCustomerAsync(Guid customerId, CancellationToken cancellationToken) =>
        await db.Customers.AsNoTracking()
            .Where(c => c.Id == customerId)
            .Select(c => new LedgerCustomer(c.Id, c.Code, c.Name, c.Phone, c.IsActive))
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new NotFoundException("Customer not found.");

    private async Task<Customer> FindActiveCustomerAsync(Guid customerId, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.AsNoTracking().SingleOrDefaultAsync(c => c.Id == customerId, cancellationToken)
            ?? throw new NotFoundException("Customer not found.");
        if (!customer.IsActive)
        {
            throw new BusinessRuleException("This customer is inactive. Activate the customer before changing the khata.");
        }
        return customer;
    }

    private Task<List<LedgerEntry>> LoadEntriesAsync(Guid customerId, CancellationToken cancellationToken) =>
        db.LedgerEntries.AsNoTracking()
            .Where(e => e.CustomerId == customerId)
            .ToListAsync(cancellationToken);

    private static CustomerBalanceSummary Summarize(IReadOnlyCollection<LedgerEntry> entries)
    {
        var totals = LedgerMath.Totals(entries);
        return CustomerBalanceSummary.From(totals.TotalCharged, totals.TotalReceived);
    }

    /// <summary>All rows of a khata in order, each with its running balance and who created it.</summary>
    private async Task<List<LedgerEntryResponse>> BuildRowsAsync(List<LedgerEntry> entries, bool customerIsActive,
        CancellationToken cancellationToken)
    {
        var reversedBy = entries
            .Where(e => e.ReversesEntryId.HasValue)
            .ToDictionary(e => e.ReversesEntryId!.Value, e => e.Id);

        var userIds = entries.Where(e => e.CreatedByUserId.HasValue).Select(e => e.CreatedByUserId!.Value).Distinct().ToList();
        var userNames = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName })
            .ToDictionaryAsync(u => u.Id, u => u.UserName, cancellationToken);

        return LedgerMath.WithRunningBalance(entries).Select(r =>
        {
            var e = r.Entry;
            var reversedByEntryId = reversedBy.TryGetValue(e.Id, out var reversalId) ? reversalId : (Guid?)null;
            var canReverse = customerIsActive &&
                             e.ReversesEntryId is null &&
                             reversedByEntryId is null &&
                             e.EntryType is LedgerEntryType.OpeningBalance or LedgerEntryType.Adjustment;

            return new LedgerEntryResponse(
                e.Id, e.EntryNumber, e.EntryDate, e.EntryType, e.ReferenceNumber, e.Description,
                e.Debit, e.Credit, r.Balance, CustomerBalanceSummary.StatusOf(r.Balance),
                e.Reason, e.ReversesEntryId, reversedByEntryId, canReverse, e.CreatedAtUtc,
                e.CreatedByUserId is { } uid ? userNames.GetValueOrDefault(uid) : null,
                e.SaleId, e.PaymentId);
        }).ToList();
    }

    private async Task<LedgerEntryResponse> GetEntryAsync(Customer customer, Guid entryId, CancellationToken cancellationToken)
    {
        var entries = await LoadEntriesAsync(customer.Id, cancellationToken);
        var rows = await BuildRowsAsync(entries, customer.IsActive, cancellationToken);
        return rows.Single(r => r.Id == entryId);
    }

    private static ConflictException AlreadyReversed(LedgerEntry original) =>
        new($"Entry {original.ReferenceNumber ?? "#" + original.EntryNumber} has already been reversed.");
}
