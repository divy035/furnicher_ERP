using Furniture.Domain.Common;
using Furniture.Domain.Entities;

namespace Furniture.Tests.Domain;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("2.345", "2.35")]   // half rounds away from zero (not banker's rounding → 2.34)
    [InlineData("2.344", "2.34")]
    [InlineData("-2.345", "-2.35")]
    [InlineData("0.005", "0.01")]
    [InlineData("1000", "1000.00")]
    public void Round_uses_half_away_from_zero_to_paise(string input, string expected)
    {
        Assert.Equal(decimal.Parse(expected), Money.Round(decimal.Parse(input)));
    }

    [Fact]
    public void Ledger_signed_amount_is_debit_minus_credit()
    {
        Assert.Equal(500m, new LedgerEntry { Debit = 500m }.SignedAmount);
        Assert.Equal(-300m, new LedgerEntry { Credit = 300m }.SignedAmount);
    }

    [Fact]
    public void Document_numbers_are_padded_with_prefix()
    {
        var counter = new DocumentCounter { Prefix = "INV-", PadLength = 6 };
        Assert.Equal("INV-000042", counter.Format(42));
    }
}
