using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Domain.Enums;

namespace Furniture.Application.DTOs.Reports;

// ---------------------------------------------------------------------------
// Requests
// ---------------------------------------------------------------------------

public enum OutstandingType
{
    /// <summary>Customers who owe money (balance above ₹0). The default.</summary>
    Due,
    /// <summary>Customers who have paid in advance (balance below ₹0).</summary>
    Advance,
    /// <summary>Every customer, including settled ones (balance ₹0).</summary>
    All
}

public enum OutstandingSortBy { Balance, Name, Code, LastPayment }

/// <summary>
/// Who owes money. The balance is calculated from the ledger (Σ debit − Σ credit), the same rule the khata uses.
/// </summary>
public sealed class OutstandingReportQuery
{
    /// <summary>Part of the customer's name, code or phone number.</summary>
    public string? Search { get; set; }
    public OutstandingType Type { get; set; } = OutstandingType.Due;
    /// <summary>Only customers whose balance is at least this many rupees (either way: due or advance).</summary>
    public decimal? MinAmount { get; set; }
    /// <summary>Default: the largest balance first.</summary>
    public OutstandingSortBy SortBy { get; set; } = OutstandingSortBy.Balance;
    public SortDirection SortDirection { get; set; } = SortDirection.Desc;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public enum ReportGroupBy { Day, Month }

/// <summary>Anything with a from/to date range (used by one shared validator).</summary>
public interface IReportRange
{
    DateOnly? From { get; }
    DateOnly? To { get; }
}

/// <summary>
/// Date-wise sales. <b>from</b> and <b>to</b> are invoice dates (yyyy-MM-dd, inclusive); by default
/// the 1st of this month until today. Only active invoices count towards the totals; cancelled invoices
/// are reported separately.
/// </summary>
public sealed class SalesReportQuery : IReportRange
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public ReportGroupBy GroupBy { get; set; } = ReportGroupBy.Day;
    public Guid? CustomerId { get; set; }
}

/// <summary>
/// Date-wise receipts (payments). <b>from</b> and <b>to</b> are payment dates; by default the 1st of this
/// month until today. Only active payments count towards the totals; reversed payments are reported separately.
/// </summary>
public sealed class ReceiptsReportQuery : IReportRange
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public ReportGroupBy GroupBy { get; set; } = ReportGroupBy.Day;
    public Guid? CustomerId { get; set; }
    public PaymentMode? Mode { get; set; }
}

// ---------------------------------------------------------------------------
// Responses
// ---------------------------------------------------------------------------

public sealed record OutstandingRow(
    Guid CustomerId,
    string Code,
    string Name,
    string Phone,
    bool IsActive,
    decimal Balance,      // signed: positive = the customer owes, negative = advance
    BalanceStatus Status,
    decimal Amount,       // the balance without its sign: show this next to the status
    DateOnly? LastSaleDate,
    DateOnly? LastPaymentDate);

/// <summary>
/// Totals for ALL customers that match the filters (not just this page).
/// totalDue adds up the positive balances, totalAdvance the negative ones (shown as a positive number),
/// netBalance = totalDue − totalAdvance = Σ of the ledger for these customers.
/// </summary>
public sealed record OutstandingSummary(int CustomerCount, decimal TotalDue, decimal TotalAdvance, decimal NetBalance);

public sealed record OutstandingReportResponse(OutstandingSummary Summary, PagedResult<OutstandingRow> Customers);

/// <summary>One day or month. <b>period</b> is the day, or the 1st of the month; <b>label</b> is "2026-04-15" or "2026-04".</summary>
public sealed record SalesReportRow(
    DateOnly Period,
    string Label,
    int InvoiceCount,
    decimal SubTotal,
    decimal DiscountTotal,
    decimal GrandTotal);

public sealed record SalesReportSummary(
    int InvoiceCount,
    decimal SubTotal,
    decimal DiscountTotal,
    decimal GrandTotal,
    int CancelledInvoiceCount,
    decimal CancelledTotal);

public sealed record SalesReportResponse(
    DateOnly From,
    DateOnly To,
    ReportGroupBy GroupBy,
    SalesReportSummary Summary,
    IReadOnlyList<SalesReportRow> Rows);

public sealed record ReceiptsReportRow(DateOnly Period, string Label, int PaymentCount, decimal Amount);

public sealed record PaymentModeTotal(PaymentMode Mode, int PaymentCount, decimal Amount);

public sealed record ReceiptsReportSummary(
    int PaymentCount,
    decimal TotalReceived,
    int ReversedPaymentCount,
    decimal ReversedTotal,
    IReadOnlyList<PaymentModeTotal> ByMode);

public sealed record ReceiptsReportResponse(
    DateOnly From,
    DateOnly To,
    ReportGroupBy GroupBy,
    ReceiptsReportSummary Summary,
    IReadOnlyList<ReceiptsReportRow> Rows);

/// <summary>A generated CSV file, ready to download.</summary>
public sealed record CsvFile(string FileName, byte[] Content);
