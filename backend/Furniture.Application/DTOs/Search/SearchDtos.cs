using Furniture.Domain.Enums;

namespace Furniture.Application.DTOs.Search;

/// <summary>The search box in the app header: one text, searched across the whole business.</summary>
public sealed class SearchQuery
{
    /// <summary>At least 2 characters: part of a name, code, phone number, or invoice / receipt / quotation number.</summary>
    public string? Q { get; set; }
}

public sealed record CustomerSearchHit(Guid Id, string Code, string Name, string Phone, bool IsActive);

/// <summary>No cost price here: Staff use the search too.</summary>
public sealed record ItemSearchHit(Guid Id, string Code, string Name, string? CategoryName, string Unit, decimal SellingPrice, bool TracksStock, decimal CurrentStock, bool IsActive);

public sealed record InvoiceSearchHit(Guid Id, string InvoiceNumber, DateOnly InvoiceDate, string CustomerName, SaleStatus Status, decimal GrandTotal);

public sealed record ReceiptSearchHit(Guid Id, string ReceiptNumber, DateOnly PaymentDate, string CustomerName, PaymentStatus Status, decimal Amount);

public sealed record QuotationSearchHit(Guid Id, string QuotationNumber, DateOnly QuotationDate, string ToName, decimal GrandTotal);

/// <summary>
/// At most <see cref="SearchResponse.MaxPerKind"/> hits of each kind (best matches first). "More…" in the app opens the
/// full list screen with the same search text.
/// </summary>
public sealed record SearchResponse(
    string Q,
    IReadOnlyList<CustomerSearchHit> Customers,
    IReadOnlyList<ItemSearchHit> Items,
    IReadOnlyList<InvoiceSearchHit> Invoices,
    IReadOnlyList<ReceiptSearchHit> Receipts,
    IReadOnlyList<QuotationSearchHit> Quotations)
{
    public const int MaxPerKind = 5;
}
