using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Domain.Enums;

namespace Furniture.Application.DTOs.Payments;

// ---------------------------------------------------------------------------
// Requests
// ---------------------------------------------------------------------------

/// <summary>
/// Record money received from a customer. It reduces what the customer owes (it is applied to the
/// whole khata, not to one invoice). A part payment is fine: just enter the amount received.
/// <para><b>mode</b>: Cash, BankTransfer, Upi, Cheque, Card or Other.</para>
/// <para><b>referenceNumber</b>: UPI transaction id, bank reference or cheque number. Required for Cheque.</para>
/// <para><b>paymentDate</b>: optional (default today); may be in the past, not the future.</para>
/// <para><b>clientRequestId</b>: optional GUID. If the same request is sent again (double click, network
/// drop) the server returns the payment it already recorded instead of recording it twice.</para>
/// </summary>
public sealed record CreatePaymentRequest(
    Guid CustomerId,
    decimal Amount,
    PaymentMode? Mode,
    DateOnly? PaymentDate,
    string? ReferenceNumber,
    string? Notes,
    Guid? ClientRequestId);

/// <summary>Reverse a payment (Admin only), for example a bounced cheque or a wrong entry. The reason is mandatory.</summary>
public sealed record ReversePaymentRequest(string Reason, DateOnly? ReversalDate);

public enum PaymentStatusFilter { All, Active, Reversed }

public enum PaymentSortBy { PaymentDate, ReceiptNumber, Amount, Customer }

/// <summary>Filters for the payment list. All optional. Default: newest first.</summary>
public sealed class PaymentListQuery
{
    /// <summary>Part of the receipt number, reference number, or the customer's name, code or phone.</summary>
    public string? Search { get; set; }
    /// <summary>
    /// Where to look for <see cref="Search"/>: everywhere (default), the receipt number (also the payment's
    /// reference number), or the customer's name, code or phone.
    /// </summary>
    public DocumentSearchField SearchIn { get; set; } = DocumentSearchField.All;
    public Guid? CustomerId { get; set; }
    public PaymentStatusFilter Status { get; set; } = PaymentStatusFilter.All;
    public PaymentMode? Mode { get; set; }
    /// <summary>Payment date from (yyyy-MM-dd), inclusive.</summary>
    public DateOnly? From { get; set; }
    /// <summary>Payment date to (yyyy-MM-dd), inclusive.</summary>
    public DateOnly? To { get; set; }
    public PaymentSortBy SortBy { get; set; } = PaymentSortBy.PaymentDate;
    public SortDirection SortDirection { get; set; } = SortDirection.Desc;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

// ---------------------------------------------------------------------------
// Responses
// ---------------------------------------------------------------------------

public sealed record PaymentListItem(
    Guid Id,
    string ReceiptNumber,
    DateOnly PaymentDate,
    Guid CustomerId,
    string CustomerCode,
    string CustomerName,
    decimal Amount,
    PaymentMode Mode,
    string? ReferenceNumber,
    PaymentStatus Status);

public sealed record PaymentCustomer(Guid Id, string Code, string Name, string? Phone);

/// <summary>
/// A payment/receipt. <b>customerBalance</b> is the customer's balance right now (after this payment
/// and everything else), so the receipt can show what is still due, or the advance.
/// </summary>
public sealed record PaymentResponse(
    Guid Id,
    string ReceiptNumber,
    DateOnly PaymentDate,
    PaymentCustomer Customer,
    decimal Amount,
    PaymentMode Mode,
    string? ReferenceNumber,
    string? Notes,
    PaymentStatus Status,
    DateTime? ReversedAtUtc,
    string? ReversedBy,
    string? ReversalReason,
    DateOnly? ReversalDate,
    CustomerBalanceSummary CustomerBalance,
    DateTime CreatedAtUtc,
    string? CreatedBy);

/// <summary>Result of recording a payment. AlreadyExisted is true when a retried request returned the original payment.</summary>
public sealed record CreatePaymentResult(PaymentResponse Payment, bool AlreadyExisted);
