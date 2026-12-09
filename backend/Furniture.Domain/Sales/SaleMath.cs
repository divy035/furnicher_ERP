using Furniture.Domain.Common;

namespace Furniture.Domain.Sales;

/// <summary>
/// Invoice arithmetic, in ONE place. The server always calculates totals; it never trusts
/// totals sent by a client.
///
///   Gross (line)  = Money.Round(Quantity × UnitPrice)        e.g. 2.5 sq ft × ₹99.99 = ₹249.98 (rounded half away from zero)
///   Line total    = Gross − Discount
///   Sub total     = Σ Gross       Discount total = Σ Discount       Tax = 0 (tax is off until confirmed)
///   Grand total   = Sub total − Discount total + Tax
///
/// Rounding is per line, so the invoice total is always exactly the sum of the printed line totals.
/// </summary>
public static class SaleMath
{
    public static decimal Gross(decimal quantity, decimal unitPrice) => Money.Round(quantity * unitPrice);

    public static decimal LineTotal(decimal gross, decimal discount) => gross - discount;

    public static SaleTotals Totals(IEnumerable<(decimal Gross, decimal Discount)> lines)
    {
        var subTotal = 0m;
        var discountTotal = 0m;
        foreach (var (gross, discount) in lines)
        {
            subTotal += gross;
            discountTotal += discount;
        }
        return new SaleTotals(subTotal, discountTotal, 0m, subTotal - discountTotal);
    }
}

public readonly record struct SaleTotals(decimal SubTotal, decimal DiscountTotal, decimal TaxTotal, decimal GrandTotal);
