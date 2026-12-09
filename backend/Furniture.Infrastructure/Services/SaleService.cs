using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Sales;
using Furniture.Application.Interfaces;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Domain.Ledger;
using Furniture.Domain.Sales;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Sales invoices.
///
/// Creating an invoice saves, in ONE database transaction:
///   the invoice and its lines  +  one ledger debit for the customer  +  one stock reduction per
///   stock item  +  the audit record.
/// If anything fails (for example not enough stock for the last line) nothing is saved, and the
/// invoice number goes back to the counter, so there are no half-saved invoices and no gaps.
///
/// Safe to retry: if the client sends the same <c>clientRequestId</c> again (double click, network
/// drop), the original invoice is returned and nothing new is created. The database enforces this
/// with a unique index, so even two simultaneous retries create only one invoice.
///
/// Cancelling (Admin) never deletes anything. It marks the invoice cancelled, adds an equal and
/// opposite ledger credit and puts the stock back — each exactly once.
/// </summary>
public sealed class SaleService(
    AppDbContext db,
    DocumentNumberGenerator numbers,
    StockPoster stock,
    IAuditLogger audit,
    ICurrentUser currentUser,
    TimeProvider clock) : ISaleService
{
    private const string AuditEntity = "Sale";
    private const string ClientRequestIndex = "IX_Sales_ClientRequestId";

    // ---------------------------------------------------------------- queries

    public async Task<PagedResult<SaleListItem>> ListAsync(SaleListQuery query, CancellationToken cancellationToken)
    {
        var sales = db.Sales.AsNoTracking();

        sales = query.Status switch
        {
            SaleStatusFilter.Active => sales.Where(s => s.Status == SaleStatus.Active),
            SaleStatusFilter.Cancelled => sales.Where(s => s.Status == SaleStatus.Cancelled),
            _ => sales
        };

        if (query.CustomerId is { } customerId)
        {
            sales = sales.Where(s => s.CustomerId == customerId);
        }
        if (query.From is { } from)
        {
            sales = sales.Where(s => s.InvoiceDate >= from);
        }
        if (query.To is { } to)
        {
            sales = sales.Where(s => s.InvoiceDate <= to);
        }

        var term = TextInput.CleanLine(query.Search);
        if (term is not null)
        {
            // Phones are stored as digits only, so "98765 43210" searches for "9876543210".
            var digits = new string(term.Where(char.IsAsciiDigit).ToArray());
            var phoneTerm = digits.Length >= 3 ? digits : null;

            // EF Core sends the term as a parameter and escapes LIKE wildcards: injection-safe.
            sales = sales.Where(s =>
                s.InvoiceNumber.Contains(term) ||
                s.Customer.Name.Contains(term) ||
                s.Customer.Code.Contains(term) ||
                (phoneTerm != null && s.Customer.Phone.Contains(phoneTerm)));
        }

        var totalCount = await sales.CountAsync(cancellationToken);

        var desc = query.SortDirection == SortDirection.Desc;
        // The invoice number is the last tie-breaker so paging is stable.
        sales = query.SortBy switch
        {
            SaleSortBy.InvoiceNumber => desc ? sales.OrderByDescending(s => s.InvoiceNumber) : sales.OrderBy(s => s.InvoiceNumber),
            SaleSortBy.Total => desc
                ? sales.OrderByDescending(s => s.GrandTotal).ThenByDescending(s => s.InvoiceNumber)
                : sales.OrderBy(s => s.GrandTotal).ThenBy(s => s.InvoiceNumber),
            SaleSortBy.Customer => desc
                ? sales.OrderByDescending(s => s.Customer.Name).ThenByDescending(s => s.InvoiceNumber)
                : sales.OrderBy(s => s.Customer.Name).ThenBy(s => s.InvoiceNumber),
            _ => desc
                ? sales.OrderByDescending(s => s.InvoiceDate).ThenByDescending(s => s.InvoiceNumber)
                : sales.OrderBy(s => s.InvoiceDate).ThenBy(s => s.InvoiceNumber)
        };

        var page = await sales
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(s => new SaleListItem(
                s.Id, s.InvoiceNumber, s.InvoiceDate, s.CustomerId, s.Customer.Code, s.Customer.Name,
                s.Status, s.Lines.Count, s.GrandTotal))
            .ToListAsync(cancellationToken);

        return new PagedResult<SaleListItem>(page, query.Page, query.PageSize, totalCount);
    }

    public Task<SaleResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        BuildResponseAsync(id, cancellationToken);

    // ---------------------------------------------------------------- create

    public async Task<CreateSaleResult> CreateAsync(CreateSaleRequest request, CancellationToken cancellationToken)
    {
        // A retried request returns the invoice that was already made.
        if (request.ClientRequestId is { } key &&
            await FindRetriedAsync(key, request, cancellationToken) is { } earlier)
        {
            return new CreateSaleResult(earlier, AlreadyExisted: true);
        }

        try
        {
            var created = await CreateCoreAsync(request, cancellationToken);
            return new CreateSaleResult(created, AlreadyExisted: false);
        }
        catch (DbUpdateException ex) when (request.ClientRequestId is not null && ex.IsUniqueViolation(ClientRequestIndex))
        {
            // Two identical requests arrived at the same moment; the other one won. Return its invoice.
            db.ChangeTracker.Clear();
            var winner = await FindRetriedAsync(request.ClientRequestId.Value, request, cancellationToken)
                ?? throw new ConflictException("This invoice request was already processed.");
            return new CreateSaleResult(winner, AlreadyExisted: true);
        }
    }

    private async Task<SaleResponse> CreateCoreAsync(CreateSaleRequest request, CancellationToken cancellationToken)
    {
        var customer = await db.Customers.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == request.CustomerId, cancellationToken)
            ?? throw new RequestValidationException("customerId", "Customer not found.");
        if (!customer.IsActive)
        {
            throw new BusinessRuleException(
                $"{customer.Name} ({customer.Code}) is inactive. Activate the customer before creating an invoice.");
        }

        var invoiceDate = request.InvoiceDate ?? BusinessDate.Today(clock);

        // ---- check every line and calculate its amounts (server-side; client totals are never used)
        var itemIds = request.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, cancellationToken);

        var errors = new Dictionary<string, string[]>();
        var prepared = new List<PreparedLine>();
        for (var i = 0; i < request.Lines.Count; i++)
        {
            var line = request.Lines[i];
            if (!items.TryGetValue(line.ItemId, out var item))
            {
                errors[$"lines[{i}].itemId"] = ["Item not found."];
                continue;
            }
            if (!item.IsActive)
            {
                errors[$"lines[{i}].itemId"] = [$"{item.Name} ({item.Code}) is inactive and cannot be sold."];
                continue;
            }

            var unitPrice = line.UnitPrice ?? item.SellingPrice;
            var gross = SaleMath.Gross(line.Quantity, unitPrice);
            if (gross > ItemRules.MaxPrice)
            {
                errors[$"lines[{i}].quantity"] = [$"The amount for this line cannot be more than {Rupees.Format(ItemRules.MaxPrice)}."];
                continue;
            }
            if (line.DiscountAmount > gross)
            {
                errors[$"lines[{i}].discountAmount"] =
                    [$"Discount cannot be more than the line amount ({Rupees.Format(gross)})."];
                continue;
            }
            prepared.Add(new PreparedLine(i + 1, item, line.Quantity, unitPrice, gross, line.DiscountAmount));
        }
        if (errors.Count > 0)
        {
            throw new RequestValidationException(errors);
        }

        var totals = SaleMath.Totals(prepared.Select(p => (p.Gross, p.Discount)));
        if (totals.GrandTotal <= 0)
        {
            throw new RequestValidationException("lines", "The invoice total must be greater than ₹0.");
        }
        if (totals.GrandTotal > ItemRules.MaxPrice)
        {
            throw new RequestValidationException("lines",
                $"The invoice total cannot be more than {Rupees.Format(ItemRules.MaxPrice)}.");
        }

        // ---- everything below is saved together, or not at all
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var invoiceNumber = await numbers.NextAsync(DocumentType.SaleInvoice, cancellationToken);

        var sale = new Sale
        {
            InvoiceNumber = invoiceNumber,
            InvoiceDate = invoiceDate,
            CustomerId = customer.Id,
            Status = SaleStatus.Active,
            SubTotal = totals.SubTotal,
            DiscountTotal = totals.DiscountTotal,
            TaxTotal = totals.TaxTotal,
            GrandTotal = totals.GrandTotal,
            Notes = TextInput.CleanMultiline(request.Notes),
            ClientRequestId = request.ClientRequestId
        };
        var lines = new List<(SaleLine Line, PreparedLine Prepared)>();
        foreach (var p in prepared)
        {
            var line = new SaleLine
            {
                LineNumber = p.LineNumber,
                ItemId = p.Item.Id,
                ItemName = p.Item.Name,   // copied, so renaming the item later does not change this invoice
                Unit = p.Item.Unit,
                Quantity = p.Quantity,
                UnitPrice = p.UnitPrice,
                DiscountAmount = p.Discount,
                TaxRatePercent = 0m,
                TaxAmount = 0m,
                LineTotal = SaleMath.LineTotal(p.Gross, p.Discount)
            };
            sale.Lines.Add(line);
            lines.Add((line, p));
        }
        db.Sales.Add(sale);

        // The customer's khata: ONE debit for the whole invoice.
        db.LedgerEntries.Add(new LedgerEntry
        {
            CustomerId = customer.Id,
            EntryDate = invoiceDate,
            EntryType = LedgerEntryType.Sale,
            Debit = totals.GrandTotal,
            Credit = 0m,
            Description = $"Sale {invoiceNumber} ({lines.Count} {(lines.Count == 1 ? "item" : "items")})",
            ReferenceNumber = invoiceNumber,
            SaleId = sale.Id
        });

        // Stock goes down once per stock item. Always in the same order (by item), so two
        // invoices touching the same items can never wait on each other in a circle.
        foreach (var (line, p) in lines.Where(l => l.Prepared.Item.TracksStock).OrderBy(l => l.Prepared.Item.Id))
        {
            await stock.ApplyAsync(p.Item.Id, -p.Quantity, StockMovementType.Sale, invoiceDate,
                $"Sale {invoiceNumber}", sale.Id, line.Id, cancellationToken);
        }

        audit.Add("Sale.Created", AuditEntity, sale.Id.ToString(), DescribeCreated(sale, customer, prepared));

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(sale.Id, cancellationToken);
    }

    // ---------------------------------------------------------------- cancel

    public async Task<SaleResponse> CancelAsync(Guid id, CancelSaleRequest request, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var sale = await db.Sales.AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new { s.Id, s.InvoiceNumber, s.InvoiceDate, s.CustomerId, s.Status, s.GrandTotal })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Invoice not found.");

        if (sale.Status == SaleStatus.Cancelled)
        {
            throw new ConflictException($"Invoice {sale.InvoiceNumber} is already cancelled.");
        }

        var customer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == sale.CustomerId, cancellationToken);
        if (!customer.IsActive)
        {
            throw new BusinessRuleException(
                $"{customer.Name} ({customer.Code}) is inactive. Activate the customer before cancelling their invoice.");
        }

        var date = request.CancellationDate ?? BusinessDate.Today(clock);
        if (date < sale.InvoiceDate)
        {
            throw new RequestValidationException("cancellationDate",
                $"Cancellation date cannot be before the invoice date ({sale.InvoiceDate:dd-MM-yyyy}).");
        }
        var reason = TextInput.CleanLine(request.Reason)!;

        // Claim the cancellation with ONE conditional UPDATE. If two admins click at the same moment,
        // SQL Server lets only one of them change an "Active" invoice; the other gets 0 rows → 409.
        var now = clock.GetUtcNow().UtcDateTime;
        var userId = currentUser.UserId;
        var claimed = await db.Sales
            .Where(s => s.Id == id && s.Status == SaleStatus.Active)
            .ExecuteUpdateAsync(set => set
                .SetProperty(s => s.Status, SaleStatus.Cancelled)
                .SetProperty(s => s.CancelledAtUtc, now)
                .SetProperty(s => s.CancelledByUserId, userId)
                .SetProperty(s => s.CancellationReason, reason)
                .SetProperty(s => s.UpdatedAtUtc, now)
                .SetProperty(s => s.UpdatedByUserId, userId), cancellationToken);
        if (claimed == 0)
        {
            throw new ConflictException($"Invoice {sale.InvoiceNumber} is already cancelled.");
        }

        // Undo the khata charge with an equal and opposite entry (the original stays untouched).
        var charge = await db.LedgerEntries.AsNoTracking()
            .SingleAsync(e => e.SaleId == id && e.EntryType == LedgerEntryType.Sale, cancellationToken);
        db.LedgerEntries.Add(LedgerPoster.CreateReversal(charge, date, reason));

        // Put back exactly what this invoice took out (services never had a movement).
        var taken = await db.StockMovements.AsNoTracking()
            .Where(m => m.SaleId == id && m.MovementType == StockMovementType.Sale)
            .OrderBy(m => m.ItemId)
            .ToListAsync(cancellationToken);
        foreach (var movement in taken)
        {
            await stock.ApplyAsync(movement.ItemId, -movement.Quantity, StockMovementType.SaleCancellation, date,
                $"Sale {sale.InvoiceNumber} cancelled: {reason}", id, movement.SaleLineId, cancellationToken);
        }

        audit.Add("Sale.Cancelled", AuditEntity, id.ToString(),
            $"Invoice {sale.InvoiceNumber} of {customer.Code} ({Rupees.Format(sale.GrandTotal)}) cancelled on {date:yyyy-MM-dd}; " +
            $"{taken.Count} stock line(s) returned. Reason: {reason}.");

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(id, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private sealed record PreparedLine(
        int LineNumber, Item Item, decimal Quantity, decimal UnitPrice, decimal Gross, decimal Discount);

    /// <summary>
    /// The invoice already created for this clientRequestId, if the retried request is the same
    /// one. A request id reused for a different customer or different lines is a client bug → 409.
    /// </summary>
    private async Task<SaleResponse?> FindRetriedAsync(Guid clientRequestId, CreateSaleRequest request,
        CancellationToken cancellationToken)
    {
        var existing = await db.Sales.AsNoTracking()
            .Where(s => s.ClientRequestId == clientRequestId)
            .Select(s => new
            {
                s.Id,
                s.CustomerId,
                Lines = s.Lines.OrderBy(l => l.LineNumber).Select(l => new { l.ItemId, l.Quantity }).ToList()
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            return null;
        }

        var sameRequest = existing.CustomerId == request.CustomerId &&
                          existing.Lines.Count == request.Lines.Count &&
                          existing.Lines.Zip(request.Lines).All(p => p.First.ItemId == p.Second.ItemId && p.First.Quantity == p.Second.Quantity);
        if (!sameRequest)
        {
            throw new ConflictException(
                "This clientRequestId was already used for a different invoice. Use a new one for a new invoice.");
        }
        return await BuildResponseAsync(existing.Id, cancellationToken);
    }

    private static string DescribeCreated(Sale sale, Customer customer, IReadOnlyList<PreparedLine> lines)
    {
        var text = $"Invoice {sale.InvoiceNumber} for {customer.Code} '{customer.Name}': {lines.Count} line(s), " +
                   $"total {Rupees.Format(sale.GrandTotal)}, dated {sale.InvoiceDate:yyyy-MM-dd}.";
        if (sale.DiscountTotal > 0)
        {
            text += $" Discount {Rupees.Format(sale.DiscountTotal)}.";
        }
        var overrides = lines.Where(l => l.UnitPrice != l.Item.SellingPrice)
            .Select(l => $"{l.Item.Code} {Rupees.Format(l.Item.SellingPrice)} → {Rupees.Format(l.UnitPrice)}").ToList();
        if (overrides.Count > 0)
        {
            text += $" Price changed from list: {string.Join(", ", overrides)}.";
        }
        return text;
    }

    private async Task<SaleResponse> BuildResponseAsync(Guid id, CancellationToken cancellationToken)
    {
        var sale = await db.Sales.AsNoTracking()
            .Include(s => s.Customer)
            .Include(s => s.Lines)
            .SingleOrDefaultAsync(s => s.Id == id, cancellationToken)
            ?? throw new NotFoundException("Invoice not found.");

        var itemIds = sale.Lines.Select(l => l.ItemId).Distinct().ToList();
        var itemCodes = await db.Items.AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => i.Code, cancellationToken);

        var userIds = new[] { sale.CreatedByUserId, sale.CancelledByUserId }
            .Where(u => u.HasValue).Select(u => u!.Value).Distinct().ToList();
        var userNames = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName })
            .ToDictionaryAsync(u => u.Id, u => u.UserName, cancellationToken);

        DateOnly? cancellationDate = null;
        if (sale.Status == SaleStatus.Cancelled)
        {
            cancellationDate = await db.LedgerEntries.AsNoTracking()
                .Where(e => e.SaleId == id && e.EntryType == LedgerEntryType.SaleCancellation)
                .Select(e => (DateOnly?)e.EntryDate)
                .SingleOrDefaultAsync(cancellationToken);
        }

        string? NameOf(Guid? userId) => userId is { } uid ? userNames.GetValueOrDefault(uid) : null;

        var lines = sale.Lines.OrderBy(l => l.LineNumber).Select(l => new SaleLineResponse(
            l.Id, l.LineNumber, l.ItemId, itemCodes.GetValueOrDefault(l.ItemId), l.ItemName, l.Unit,
            l.Quantity, l.UnitPrice, SaleMath.Gross(l.Quantity, l.UnitPrice), l.DiscountAmount, l.LineTotal)).ToList();

        return new SaleResponse(
            sale.Id, sale.InvoiceNumber, sale.InvoiceDate,
            new SaleCustomer(sale.Customer.Id, sale.Customer.Code, sale.Customer.Name, sale.Customer.Phone),
            sale.Status, lines, sale.SubTotal, sale.DiscountTotal, sale.TaxTotal, sale.GrandTotal, sale.Notes,
            sale.CancelledAtUtc, NameOf(sale.CancelledByUserId), sale.CancellationReason, cancellationDate,
            sale.CreatedAtUtc, NameOf(sale.CreatedByUserId));
    }
}
