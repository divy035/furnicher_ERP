using Furniture.Domain.Sales;

namespace Furniture.Tests.Sales;

/// <summary>Invoice arithmetic (pure rules, no database).</summary>
public sealed class SaleMathTests
{
    [Theory]
    [InlineData(2, 100, 200.00)]
    [InlineData(2.5, 99.99, 249.98)]    // 249.975 rounds half away from zero
    [InlineData(0.001, 100, 0.10)]
    [InlineData(12.375, 80, 990.00)]
    [InlineData(3, 33.33, 99.99)]
    public void Line_amount_is_rounded_to_paise(double quantity, double price, double expected)
    {
        Assert.Equal((decimal)expected, SaleMath.Gross((decimal)quantity, (decimal)price));
    }

    [Fact]
    public void Line_total_is_amount_minus_discount()
    {
        Assert.Equal(900m, SaleMath.LineTotal(1000m, 100m));
        Assert.Equal(0m, SaleMath.LineTotal(1000m, 1000m));
    }

    [Fact]
    public void Invoice_total_is_the_sum_of_the_rounded_lines()
    {
        // 3 lines of 33.335 → each rounds to 33.34 (3 × 33.34 = 100.02, not 100.005 → 100.01)
        var lines = Enumerable.Range(0, 3).Select(_ => (Gross: SaleMath.Gross(1m, 33.335m), Discount: 0m)).ToList();

        var totals = SaleMath.Totals(lines);

        Assert.Equal(100.02m, totals.SubTotal);
        Assert.Equal(100.02m, totals.GrandTotal);
    }

    [Fact]
    public void Totals_add_up_discounts_and_leave_tax_at_zero()
    {
        var totals = SaleMath.Totals([(1000m, 100m), (500.50m, 0.50m)]);

        Assert.Equal(1500.50m, totals.SubTotal);
        Assert.Equal(100.50m, totals.DiscountTotal);
        Assert.Equal(0m, totals.TaxTotal);
        Assert.Equal(1400.00m, totals.GrandTotal);
    }
}
