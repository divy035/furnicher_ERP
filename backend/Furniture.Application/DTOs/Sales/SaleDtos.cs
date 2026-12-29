using Furniture.Application.DTOs.Common;
using Furniture.Domain.Enums;

namespace Furniture.Application.DTOs.Sales;

// ---------------------------------------------------------------------------
// Requests
// ---------------------------------------------------------------------------

/// <summary>
/// One line of a new invoice. <b>unitPrice</b> is optional: leave it out to use the item's current
/// selling price. <b>discountAmount</b> is a rupee amount taken off this line (not a percentage).
/// </summary>
public sealed record SaleLineRequest(Guid ItemId, decimal Quantity, decimal? UnitPrice, decimal DiscountAmount);

/// <summary>
/// Create a sales invoice. The server calculates every total — any total sent by the client is ignored.
/// <para><b>invoiceDate</b>: optional (default today), may be in the past but not the future.</para>
/// <para><b>clientRequestId</b>: optional. Send a new GUID for each invoice you create; if the same
/// request is retried (double click, network drop) the server returns the invoice it already made
/// instead of creating a second one.</para>
/// </summary>
public sealed record CreateSaleRequest(
    Guid CustomerId,
    DateOnly? InvoiceDate,
    IReadOnlyList<SaleLineRequest> Lines,
    string? Notes,
    Guid? ClientRequestId);

/// <summary>Cancel an invoice (Admin only). The reason is mandatory and permanent.</summary>
public sealed record CancelSaleRequest(string Reason, DateOnly? CancellationDate);

public enum SaleStatusFilter { Active, Cancelled, All }

public enum SaleSortBy { InvoiceDate, InvoiceNumber, Total, Customer }

/// <summary>Filters for the invoice list. All optional. Default: newest first.</summary>
public sealed class SaleListQuery
{
    /// <summary>Part of the invoice number, or the customer's name, code or phone.</summary>
    public string? Search { get; set; }
    /// <summary>Where to look for <see cref="Search"/>: everywhere (default), the invoice number, or the customer's name, code or phone.</summary>
    public DocumentSearchField SearchIn { get; set; } = DocumentSearchField.All;
    public Guid? CustomerId { get; set; }
    public SaleStatusFilter Status { get; set; } = SaleStatusFilter.All;
    /// <summary>Invoice date from (yyyy-MM-dd), inclusive.</summary>
    public DateOnly? From { get; set; }
    /// <summary>Invoice date to (yyyy-MM-dd), inclusive.</summary>
    public DateOnly? To { get; set; }
    public SaleSortBy SortBy { get; set; } = SaleSortBy.InvoiceDate;
    public SortDirection SortDirection { get; set; } = SortDirection.Desc;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

// ---------------------------------------------------------------------------
// Responses
// ---------------------------------------------------------------------------

public sealed record SaleListItem(
    Guid Id,
    string InvoiceNumber,
    DateOnly InvoiceDate,
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    SaleStatus Status,
    int LineCount,
    decimal GrandTotal);

public sealed record SaleCustomer(Guid Id, string Code, string Name, string? Phone);

/// <summary>The quotation an invoice was made from.</summary>
public sealed record SaleQuotation(Guid Id, string QuotationNumber);

public sealed record SaleLineResponse(
    Guid Id,
    int LineNumber,
    Guid ItemId,
    string? ItemCode,
    string ItemName,
    string Unit,
    decimal Quantity,
    decimal UnitPrice,
    decimal GrossAmount,
    decimal DiscountAmount,
    decimal LineTotal);

/// <summary>A full invoice: customer, lines (names copied at the time of sale), totals and cancellation details.</summary>
public sealed record SaleResponse(
    Guid Id,
    string InvoiceNumber,
    DateOnly InvoiceDate,
    SaleCustomer Customer,
    SaleStatus Status,
    IReadOnlyList<SaleLineResponse> Lines,
    decimal SubTotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal GrandTotal,
    string? Notes,
    DateTime? CancelledAtUtc,
    string? CancelledBy,
    string? CancellationReason,
    DateOnly? CancellationDate,
    DateTime CreatedAtUtc,
    string? CreatedBy,
    SaleQuotation? Quotation);

/// <summary>Result of creating an invoice. AlreadyExisted is true when a retried request returned the original invoice.</summary>
public sealed record CreateSaleResult(SaleResponse Sale, bool AlreadyExisted);
