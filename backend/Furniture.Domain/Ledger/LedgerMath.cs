using Furniture.Domain.Entities;
using Furniture.Domain.Enums;

namespace Furniture.Domain.Ledger;

/// <summary>
/// The khata (ledger) calculation rules, in ONE place, used by every screen and report.
///
///   Signed amount of an entry = Debit − Credit   (+ increases what the customer owes)
///   Balance                   = Σ signed amounts  (opening balance, reversals, adjustments included)
///   Balance &gt; 0 → customer owes the business (Due);  &lt; 0 → advance/credit;  = 0 → settled.
///
/// Order: by EntryDate, then EntryNumber (the database's ever-increasing insert number),
/// so two entries on the same day always appear — and accumulate — in the same order.
///
/// Totals (charged / received): an entry that was reversed and the reversal entry itself
/// cancel each other exactly (a reversal is always for the full amount), so BOTH are left out
/// of the totals. This keeps "total charged" meaningful and still gives
/// totalCharged − totalReceived = balance.
/// </summary>
public static class LedgerMath
{
    /// <summary>Entries in khata order: date, then entry number.</summary>
    public static IOrderedEnumerable<LedgerEntry> InLedgerOrder(IEnumerable<LedgerEntry> entries) =>
        entries.OrderBy(e => e.EntryDate).ThenBy(e => e.EntryNumber);

    /// <summary>Each entry (in khata order) with the balance right after it.</summary>
    public static IReadOnlyList<(LedgerEntry Entry, decimal Balance)> WithRunningBalance(IEnumerable<LedgerEntry> entries)
    {
        var result = new List<(LedgerEntry, decimal)>();
        var balance = 0m;
        foreach (var entry in InLedgerOrder(entries))
        {
            balance += entry.SignedAmount;
            result.Add((entry, balance));
        }
        return result;
    }

    public static decimal Balance(IEnumerable<LedgerEntry> entries) => entries.Sum(e => e.SignedAmount);

    /// <summary>Total charged and received, leaving out reversed entries and their reversals.</summary>
    public static LedgerTotals Totals(IReadOnlyCollection<LedgerEntry> entries)
    {
        var reversedIds = entries
            .Where(e => e.ReversesEntryId.HasValue)
            .Select(e => e.ReversesEntryId!.Value)
            .ToHashSet();

        var effective = entries.Where(e => !e.ReversesEntryId.HasValue && !reversedIds.Contains(e.Id)).ToList();
        return new LedgerTotals(effective.Sum(e => e.Debit), effective.Sum(e => e.Credit));
    }

    /// <summary>
    /// The entry type used to reverse an entry: a sale is cancelled, a payment is reversed,
    /// and an opening balance or adjustment is undone with an adjustment.
    /// </summary>
    public static LedgerEntryType ReversalTypeFor(LedgerEntryType original) => original switch
    {
        LedgerEntryType.Sale => LedgerEntryType.SaleCancellation,
        LedgerEntryType.Payment => LedgerEntryType.PaymentReversal,
        LedgerEntryType.OpeningBalance or LedgerEntryType.Adjustment => LedgerEntryType.Adjustment,
        _ => throw new InvalidOperationException($"A {original} entry is itself a reversal and cannot be reversed.")
    };
}

/// <summary>Total charged (debits) and received (credits); their difference is the balance.</summary>
public readonly record struct LedgerTotals(decimal TotalCharged, decimal TotalReceived)
{
    public decimal Balance => TotalCharged - TotalReceived;
}
