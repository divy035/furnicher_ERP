using Furniture.Domain.Common;
using Furniture.Domain.Enums;

namespace Furniture.Domain.Entities;

/// <summary>
/// One line in a customer's khata. This is the single source of truth for balances.
///
/// Ledger convention:
///   Debit  = amount charged to the customer  → increases what they owe.
///   Credit = amount received from them        → decreases what they owe.
///   Balance = SUM(Debit) − SUM(Credit).
///   Positive balance = customer owes the business; negative = advance/credit.
///
/// Exactly one of Debit/Credit is greater than zero (enforced by the database).
/// Entries are immutable: a mistake is fixed by adding a reversal entry.
/// </summary>
public class LedgerEntry : TenantEntity, ICreatedAudit, IImmutableEntity
{
    /// <summary>
    /// Database-generated, ever-increasing number. Used to order entries that share
    /// the same date so running balances are always calculated in the same order.
    /// </summary>
    public long EntryNumber { get; set; }

    public Guid CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;

    /// <summary>Business date of the transaction (date only, no time).</summary>
    public DateOnly EntryDate { get; set; }
    public LedgerEntryType EntryType { get; set; }

    public decimal Debit { get; set; }
    public decimal Credit { get; set; }

    public string Description { get; set; } = string.Empty;
    /// <summary>Invoice/receipt number shown to the user, e.g. INV-000012.</summary>
    public string? ReferenceNumber { get; set; }

    public Guid? SaleId { get; set; }
    public Sale? Sale { get; set; }
    public Guid? PaymentId { get; set; }
    public Payment? Payment { get; set; }

    /// <summary>When this entry reverses another entry, points to the original.</summary>
    public Guid? ReversesEntryId { get; set; }
    public LedgerEntry? ReversesEntry { get; set; }

    /// <summary>Mandatory for reversals and adjustments (checked in the service layer).</summary>
    public string? Reason { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }

    /// <summary>Effect on the balance: +Debit or −Credit. Not stored.</summary>
    public decimal SignedAmount => Debit - Credit;
}
