using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Domain.Enums;

namespace Furniture.Application.DTOs.Ledger;

// ---------------------------------------------------------------------------
// Requests
// ---------------------------------------------------------------------------

/// <summary>
/// Filters for a customer's khata. All optional.
/// <para><b>from / to</b>: dates (yyyy-MM-dd), inclusive.</para>
/// <para><b>types</b>: repeat for several, e.g. <c>?types=Sale&amp;types=Payment</c>.</para>
/// The running balance on every row is always the customer's TRUE balance after that entry
/// (all entries count), even when some rows are hidden by a filter.
/// </summary>
public sealed class LedgerQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<LedgerEntryType>? Types { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
}

/// <summary>
/// A manual correction (Admin only), e.g. a forgotten delivery charge or a wrongly entered
/// opening balance. The reason is mandatory and permanent.
/// </summary>
public sealed record AdjustmentRequest(
    AdjustmentDirection? Direction,
    decimal Amount,
    DateOnly? EntryDate,
    string Reason);

public enum AdjustmentDirection
{
    /// <summary>Debit: the customer owes MORE.</summary>
    IncreaseDue,
    /// <summary>Credit: the customer owes LESS.</summary>
    DecreaseDue
}

/// <summary>
/// Undo a ledger entry (Admin only) by adding an equal and opposite entry. The original is never
/// changed or deleted. <b>reversalDate</b> is optional (default: today) and cannot be before the
/// original entry's date.
/// </summary>
public sealed record ReverseEntryRequest(string Reason, DateOnly? ReversalDate);

// ---------------------------------------------------------------------------
// Responses
// ---------------------------------------------------------------------------

/// <summary>A customer's khata: who, current balance, the selected period and its entries.</summary>
public sealed record CustomerLedgerResponse(
    LedgerCustomer Customer,
    CustomerBalanceSummary Summary,
    LedgerPeriod Period,
    PagedResult<LedgerEntryResponse> Entries);

public sealed record LedgerCustomer(Guid Id, string Code, string Name, string Phone, bool IsActive);

/// <summary>
/// Totals for the selected dates.
/// broughtForward = balance before <c>from</c>; closingBalance = balance at the end of <c>to</c>.
/// totalDebit / totalCredit = sums of the rows shown (after the type filter).
/// </summary>
public sealed record LedgerPeriod(
    DateOnly? From,
    DateOnly? To,
    decimal BroughtForward,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal ClosingBalance,
    BalanceStatus ClosingStatus);

/// <summary>
/// One khata row. <b>balance</b> = the customer's balance right after this entry.
/// <b>reversesEntryId</b> is set when this row undoes another entry; <b>reversedByEntryId</b>
/// when this row was undone later. <b>canReverse</b>: an Admin may reverse it from the ledger
/// (opening balance or adjustment that is not reversed yet). <b>saleId</b> / <b>paymentId</b> point to
/// the invoice or receipt the row belongs to (also on cancellation / reversal rows), so a screen can link to it.
/// </summary>
public sealed record LedgerEntryResponse(
    Guid Id,
    long EntryNumber,
    DateOnly EntryDate,
    LedgerEntryType EntryType,
    string? ReferenceNumber,
    string Description,
    decimal Debit,
    decimal Credit,
    decimal Balance,
    BalanceStatus BalanceStatus,
    string? Reason,
    Guid? ReversesEntryId,
    Guid? ReversedByEntryId,
    bool CanReverse,
    DateTime CreatedAtUtc,
    string? CreatedBy,
    Guid? SaleId = null,
    Guid? PaymentId = null);

/// <summary>A customer's balance (optionally as of a past date).</summary>
public sealed record CustomerBalanceResponse(
    Guid CustomerId,
    string Code,
    DateOnly? AsOf,
    CustomerBalanceSummary Summary);
