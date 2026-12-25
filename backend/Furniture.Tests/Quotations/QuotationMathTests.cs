using Furniture.Domain.Quotations;

namespace Furniture.Tests.Quotations;

/// <summary>
/// Quotation arithmetic (pure rules, no database). The cases are the lines of the business's own
/// OM INTERIOR quotation, so the app must give exactly the same numbers as that printed PDF.
/// </summary>
public sealed class QuotationMathTests
{
    [Theory]
    // L, W, D (0 = none), nangs, rate → Sq. Ft., amount
    [InlineData(154, 30, 24, 1, 850, 64.17, 54545)]     // Working Table: 64.17 × 850 = 54,544.50 → 54,545
    [InlineData(154, 30, 48, 1, 850, 128.33, 109081)]   // Working Table: 1,09,080.50 → 1,09,081
    [InlineData(84, 84, 18, 1, 850, 73.50, 62475)]      // Storage
    [InlineData(14.5, 39, 0, 8, 300, 31.42, 9426)]      // Glass Division: no depth → ÷ 144
    public void Lines_from_the_business_quotation_match(double l, double w, double d, int nangs, double rate,
        double expectedSqFt, double expectedAmount)
    {
        decimal? depth = d == 0 ? null : (decimal)d;
        var sqFt = QuotationMath.SqFt((decimal)l, (decimal)w, depth, nangs);
        Assert.Equal((decimal)expectedSqFt, sqFt);
        Assert.Equal((decimal)expectedAmount, QuotationMath.Amount(sqFt, (decimal)rate));
    }

    [Fact]
    public void Grand_total_of_the_business_quotation_is_235527()
    {
        var total = new[]
        {
            QuotationMath.Amount(QuotationMath.SqFt(154m, 30m, 24m, 1), 850m),
            QuotationMath.Amount(QuotationMath.SqFt(154m, 30m, 48m, 1), 850m),
            QuotationMath.Amount(QuotationMath.SqFt(84m, 84m, 18m, 1), 850m),
            QuotationMath.Amount(QuotationMath.SqFt(14.5m, 39m, null, 8), 300m)
        }.Sum();
        Assert.Equal(235_527m, total);
    }

    [Fact]
    public void Per_piece_size_is_not_rounded_before_multiplying_by_nangs()
    {
        // 14.5 × 39 ÷ 144 = 3.92708… ; rounding first would give 3.93 × 8 = 31.44 (wrong).
        Assert.Equal(31.42m, QuotationMath.SqFt(14.5m, 39m, null, 8));
    }

    [Fact]
    public void Depth_uses_1728_and_no_depth_uses_144()
    {
        Assert.Equal(1.00m, QuotationMath.SqFt(12m, 12m, 12m, 1));   // 1 cubic foot
        Assert.Equal(1.00m, QuotationMath.SqFt(12m, 12m, null, 1));  // 1 square foot
        Assert.Equal(2.00m, QuotationMath.SqFt(12m, 12m, 24m, 1));
    }

    [Fact]
    public void Amount_rounds_half_away_from_zero_to_whole_rupee()
    {
        Assert.Equal(101m, QuotationMath.Amount(1m, 100.50m));  // 100.50 → 101 (not banker's 100)
        Assert.Equal(100m, QuotationMath.Amount(1m, 100.49m));
        Assert.Equal(102m, QuotationMath.Amount(1.01m, 100.5m)); // 101.505 → 102
    }
}
