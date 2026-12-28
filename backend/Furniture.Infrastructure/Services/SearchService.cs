using Furniture.Application.Common;
using Furniture.Application.DTOs.Search;
using Furniture.Application.Interfaces;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// The header search. Uses the same matching rules as each list screen (so "More…" on a list shows the same
/// records), limited to a few hits per kind. Every query goes through the business's global query filter, so
/// only the logged-in business's data can ever be found. The text is sent as a SQL parameter and EF Core
/// escapes LIKE wildcards: injection-safe, and "%" does not match everything.
///
/// Order: exact number/code first, then names that start with the text, then the rest (newest / A-Z).
/// </summary>
public sealed class SearchService(AppDbContext db) : ISearchService
{
    private const int Take = SearchResponse.MaxPerKind;

    public async Task<SearchResponse> SearchAsync(SearchQuery query, CancellationToken cancellationToken)
    {
        var term = TextInput.CleanLine(query.Q) ?? string.Empty;

        // Phones are stored as digits only, so "98765 43210" searches for "9876543210".
        var digits = new string(term.Where(char.IsAsciiDigit).ToArray());
        var phoneTerm = digits.Length >= 3 ? digits : null;

        // One DbContext cannot run queries in parallel, so these run one after another (each is a small TOP 5).
        var customers = await db.Customers.AsNoTracking()
            .Where(c => c.Name.Contains(term) || c.Code.Contains(term) || (phoneTerm != null && c.Phone.Contains(phoneTerm)))
            .OrderByDescending(c => c.Code == term)
            .ThenByDescending(c => c.Name.StartsWith(term))
            .ThenByDescending(c => c.IsActive)
            .ThenBy(c => c.Name).ThenBy(c => c.Code)
            .Take(Take)
            .Select(c => new CustomerSearchHit(c.Id, c.Code, c.Name, c.Phone, c.IsActive))
            .ToListAsync(cancellationToken);

        var items = await db.Items.AsNoTracking()
            .Where(i => i.Name.Contains(term) || i.Code.Contains(term) || (i.Category != null && i.Category.Name.Contains(term)))
            .OrderByDescending(i => i.Code == term)
            .ThenByDescending(i => i.Name.StartsWith(term))
            .ThenByDescending(i => i.IsActive)
            .ThenBy(i => i.Name).ThenBy(i => i.Code)
            .Take(Take)
            .Select(i => new ItemSearchHit(
                i.Id, i.Code, i.Name, i.Category != null ? i.Category.Name : null, i.Unit, i.SellingPrice,
                i.TracksStock, i.CurrentStock, i.IsActive))
            .ToListAsync(cancellationToken);

        var invoices = await db.Sales.AsNoTracking()
            .Where(s =>
                s.InvoiceNumber.Contains(term) ||
                s.Customer.Name.Contains(term) ||
                s.Customer.Code.Contains(term) ||
                (phoneTerm != null && s.Customer.Phone.Contains(phoneTerm)))
            .OrderByDescending(s => s.InvoiceNumber == term)
            .ThenByDescending(s => s.InvoiceDate).ThenByDescending(s => s.InvoiceNumber)
            .Take(Take)
            .Select(s => new InvoiceSearchHit(s.Id, s.InvoiceNumber, s.InvoiceDate, s.Customer.Name, s.Status, s.GrandTotal))
            .ToListAsync(cancellationToken);

        var receipts = await db.Payments.AsNoTracking()
            .Where(p =>
                p.ReceiptNumber.Contains(term) ||
                (p.ReferenceNumber != null && p.ReferenceNumber.Contains(term)) ||
                p.Customer.Name.Contains(term) ||
                p.Customer.Code.Contains(term) ||
                (phoneTerm != null && p.Customer.Phone.Contains(phoneTerm)))
            .OrderByDescending(p => p.ReceiptNumber == term)
            .ThenByDescending(p => p.PaymentDate).ThenByDescending(p => p.ReceiptNumber)
            .Take(Take)
            .Select(p => new ReceiptSearchHit(p.Id, p.ReceiptNumber, p.PaymentDate, p.Customer.Name, p.Status, p.Amount))
            .ToListAsync(cancellationToken);

        var quotations = await db.Quotations.AsNoTracking()
            .Where(q => q.QuotationNumber.Contains(term) || q.ToName.Contains(term) || (q.ToAddress != null && q.ToAddress.Contains(term)))
            .OrderByDescending(q => q.QuotationNumber == term)
            .ThenByDescending(q => q.QuotationDate).ThenByDescending(q => q.QuotationNumber)
            .Take(Take)
            .Select(q => new QuotationSearchHit(q.Id, q.QuotationNumber, q.QuotationDate, q.ToName, q.GrandTotal))
            .ToListAsync(cancellationToken);

        return new SearchResponse(term, customers, items, invoices, receipts, quotations);
    }
}
