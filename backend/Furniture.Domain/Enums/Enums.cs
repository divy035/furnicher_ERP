namespace Furniture.Domain.Enums;

// Enums are stored in the database as readable text (e.g. "OpeningBalance"),
// not numbers, so the data is easy to understand in SSMS and safe to reorder here.

/// <summary>What caused a customer ledger (khata) entry.</summary>
public enum LedgerEntryType
{
    /// <summary>Dues the customer already had before using this app (debit), or an advance they had (credit).</summary>
    OpeningBalance,
    /// <summary>A sale invoice — debit, increases what the customer owes.</summary>
    Sale,
    /// <summary>Money received — credit, decreases what the customer owes.</summary>
    Payment,
    /// <summary>Reverses a sale — credit.</summary>
    SaleCancellation,
    /// <summary>Reverses a payment — debit.</summary>
    PaymentReversal,
    /// <summary>A manual correction with a mandatory reason — debit or credit.</summary>
    Adjustment
}

/// <summary>Why an item's stock changed.</summary>
public enum StockMovementType
{
    OpeningStock,
    StockIn,
    Sale,
    SaleCancellation,
    Adjustment
}

public enum SaleStatus
{
    Active,
    Cancelled
}

public enum PaymentStatus
{
    Active,
    Reversed
}

public enum PaymentMode
{
    Cash,
    BankTransfer,
    Upi,
    Cheque,
    Card,
    Other
}

/// <summary>Kinds of human-readable numbers the app generates (C-00001, INV-000001, RCPT-000001, ADJ-000001).</summary>
public enum DocumentType
{
    Customer,
    SaleInvoice,
    PaymentReceipt,
    LedgerAdjustment,
    Quotation
}
