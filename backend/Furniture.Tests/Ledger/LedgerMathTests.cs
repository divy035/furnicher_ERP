using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Domain.Ledger;

namespace Furniture.Tests.Ledger;

/// <summary>The khata maths on its own (no database): balances, ordering, totals, rounding.</summary>
public sealed class LedgerMathTests
{
    private static readonly DateOnly Day1 = new(2026, 4, 1);
    private long _number;

    private LedgerEntry Entry(DateOnly date, decimal debit = 0, decimal credit = 0,
        LedgerEntryType type = LedgerEntryType.Adjustment, Guid? reverses = null) => new()
    {
        Id = Guid.NewGuid(),
        EntryNumber = ++_number,
        EntryDate = date,
        EntryType = type,
        Debit = debit,
        Credit = credit,
        ReversesEntryId = reverses,
        Description = "test"
    };

    [Fact]
    public void Opening_1000_plus_charge_500_minus_receipt_300_is_1200_due()
    {
        var entries = new[]
        {
            Entry(Day1, debit: 1000, type: LedgerEntryType.OpeningBalance),
            Entry(Day1.AddDays(1), debit: 500, type: LedgerEntryType.Sale),
            Entry(Day1.AddDays(2), credit: 300, type: LedgerEntryType.Payment)
        };

        var running = LedgerMath.WithRunningBalance(entries).Select(r => r.Balance);

        Assert.Equal([1000m, 1500m, 1200m], running);
        Assert.Equal(1200m, LedgerMath.Balance(entries));
        Assert.Equal(new LedgerTotals(1500m, 300m), LedgerMath.Totals(entries));
    }

    [Fact]
    public void Running_balance_follows_date_then_entry_number_not_the_order_entries_were_typed()
    {
        // Typed in this order: a late-dated payment first, then two earlier charges on the same day.
        var payment = Entry(Day1.AddDays(5), credit: 200);
        var chargeA = Entry(Day1, debit: 100);
        var chargeB = Entry(Day1, debit: 300);

        var running = LedgerMath.WithRunningBalance([payment, chargeA, chargeB]);

        Assert.Equal([chargeA.Id, chargeB.Id, payment.Id], running.Select(r => r.Entry.Id));
        Assert.Equal([100m, 400m, 200m], running.Select(r => r.Balance));
    }

    [Fact]
    public void Receipt_larger_than_due_gives_a_negative_balance_meaning_advance()
    {
        var entries = new[] { Entry(Day1, debit: 500), Entry(Day1.AddDays(1), credit: 800) };

        Assert.Equal(-300m, LedgerMath.Balance(entries));
    }

    [Fact]
    public void Reversed_entry_and_its_reversal_are_left_out_of_totals_but_balance_stays_correct()
    {
        var opening = Entry(Day1, debit: 1000, type: LedgerEntryType.OpeningBalance);
        var reversal = Entry(Day1.AddDays(1), credit: 1000, reverses: opening.Id);
        var charge = Entry(Day1.AddDays(2), debit: 250);
        var entries = new[] { opening, reversal, charge };

        var totals = LedgerMath.Totals(entries);

        Assert.Equal(new LedgerTotals(250m, 0m), totals);
        Assert.Equal(LedgerMath.Balance(entries), totals.Balance);
    }

    [Fact]
    public void Decimal_money_has_no_floating_point_errors()
    {
        // With double, 0.1 + 0.2 = 0.30000000000000004. With decimal it is exactly 0.30.
        var entries = new[] { Entry(Day1, debit: 0.10m), Entry(Day1, debit: 0.20m) };
        Assert.Equal(0.30m, LedgerMath.Balance(entries));

        // 1,000 receipts of ₹0.01 cancel a ₹10.00 charge exactly.
        var many = new List<LedgerEntry> { Entry(Day1, debit: 10.00m) };
        many.AddRange(Enumerable.Range(0, 1000).Select(_ => Entry(Day1, credit: 0.01m)));
        Assert.Equal(0m, LedgerMath.Balance(many));
    }

    [Fact]
    public void Large_amounts_add_up_exactly()
    {
        var entries = new[]
        {
            Entry(Day1, debit: 999_999_999.99m),
            Entry(Day1, debit: 999_999_999.99m),
            Entry(Day1, credit: 0.01m)
        };

        Assert.Equal(1_999_999_999.97m, LedgerMath.Balance(entries));
    }

    [Theory]
    [InlineData(LedgerEntryType.Sale, LedgerEntryType.SaleCancellation)]
    [InlineData(LedgerEntryType.Payment, LedgerEntryType.PaymentReversal)]
    [InlineData(LedgerEntryType.OpeningBalance, LedgerEntryType.Adjustment)]
    [InlineData(LedgerEntryType.Adjustment, LedgerEntryType.Adjustment)]
    public void Each_entry_type_has_a_matching_reversal_type(LedgerEntryType original, LedgerEntryType expected)
    {
        Assert.Equal(expected, LedgerMath.ReversalTypeFor(original));
    }

    [Theory]
    [InlineData(LedgerEntryType.SaleCancellation)]
    [InlineData(LedgerEntryType.PaymentReversal)]
    public void Reversal_types_cannot_themselves_be_reversed(LedgerEntryType type)
    {
        Assert.Throws<InvalidOperationException>(() => LedgerMath.ReversalTypeFor(type));
    }

    [Fact]
    public void Empty_khata_is_settled()
    {
        Assert.Equal(0m, LedgerMath.Balance([]));
        Assert.Equal(new LedgerTotals(0m, 0m), LedgerMath.Totals([]));
        Assert.Empty(LedgerMath.WithRunningBalance([]));
    }
}
