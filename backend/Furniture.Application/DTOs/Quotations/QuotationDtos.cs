using Furniture.Application.DTOs.Common;

namespace Furniture.Application.DTOs.Quotations;

// ---------------------------------------------------------------------------
// Requests
// ---------------------------------------------------------------------------

/// <summary>
/// One quotation line. Sizes are in inches. Leave <b>depthInch</b> empty for flat work:
/// Sq. Ft. is then L × W ÷ 144 instead of L × W × D ÷ 1728. Sq. Ft. and Amount are calculated by the server.
/// </summary>
public sealed record QuotationLineRequest(
    string Description,
    decimal LengthInch,
    decimal WidthInch,
    decimal? DepthInch,
    int Nangs,
    decimal Rate);

/// <summary>
/// Create or edit a quotation. The server calculates Sq. Ft., amounts and the grand total.
/// <para><b>terms</b>: one condition per line. Leave empty to use the standard condition.</para>
/// </summary>
public sealed record SaveQuotationRequest(
    DateOnly? QuotationDate,
    string ToName,
    string? ToAddress,
    string? ToPhone,
    IReadOnlyList<QuotationLineRequest> Lines,
    string? Terms);

/// <summary>
/// Make an invoice from a quotation. Each quotation line becomes one invoice line (quantity 1, price = the
/// line's amount, the description with its size as the line text), so the invoice total equals the quotation total.
/// <para><b>customerId</b>: the customer whose khata is charged (a quotation only has a party name).</para>
/// <para><b>itemId</b>: an active item that does NOT track stock (e.g. "Furniture work"); every line uses it.</para>
/// <para><b>invoiceDate</b>: optional (default today), not in the future.</para>
/// </summary>
public sealed record ConvertQuotationRequest(Guid CustomerId, Guid ItemId, DateOnly? InvoiceDate);

public enum QuotationSortBy { QuotationDate, QuotationNumber, Total, ToName }

/// <summary>Filters for the quotation list. All optional. Default: newest first.</summary>
public sealed class QuotationListQuery
{
    /// <summary>Part of the quotation number or the party name.</summary>
    public string? Search { get; set; }
    /// <summary>Where to look for <see cref="Search"/>: everywhere (default), the number, the party name or the address.</summary>
    public QuotationSearchField SearchIn { get; set; } = QuotationSearchField.All;
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public QuotationSortBy SortBy { get; set; } = QuotationSortBy.QuotationDate;
    public SortDirection SortDirection { get; set; } = SortDirection.Desc;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public enum QuotationSearchField { All, Number, Party, Address }

// ---------------------------------------------------------------------------
// Responses
// ---------------------------------------------------------------------------

public sealed record QuotationListItem(
    Guid Id,
    string QuotationNumber,
    DateOnly QuotationDate,
    string ToName,
    string? ToAddress,
    int LineCount,
    decimal GrandTotal,
    string? InvoiceNumber);

/// <summary>The active invoice made from a quotation.</summary>
public sealed record QuotationInvoice(Guid Id, string InvoiceNumber);

public sealed record QuotationLineResponse(
    int LineNumber,
    string Description,
    decimal LengthInch,
    decimal WidthInch,
    decimal? DepthInch,
    int Nangs,
    decimal SqFt,
    decimal Rate,
    decimal Amount);

public sealed record QuotationResponse(
    Guid Id,
    string QuotationNumber,
    DateOnly QuotationDate,
    string ToName,
    string? ToAddress,
    string? ToPhone,
    IReadOnlyList<QuotationLineResponse> Lines,
    decimal GrandTotal,
    string? Terms,
    DateTime CreatedAtUtc,
    string? CreatedBy,
    DateTime? UpdatedAtUtc,
    string? UpdatedBy,
    QuotationInvoice? Invoice);
