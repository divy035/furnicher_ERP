using Furniture.Domain.Common;

namespace Furniture.Domain.Quotations;

/// <summary>
/// Quotation arithmetic, in ONE place (the frontend mirrors it only for the live preview;
/// the server's numbers are the ones saved and printed). All sizes are in inches.
///
///   Per piece   = L × W × D ÷ 1728   when depth is given   (1 cubic foot = 12 × 12 × 12 = 1728 cubic inches)
///               = L × W ÷ 144        when depth is empty   (1 square foot = 12 × 12 = 144 square inches)
///   Sq. Ft.     = round to 2 decimals (Per piece × Nangs)       — the per-piece value is NOT rounded first
///   Amount      = round to whole rupee (Sq. Ft. × Rate)          — uses the printed (rounded) Sq. Ft.
///   Grand total = Σ Amount
///
/// Rounding is "half away from zero" (54,544.50 → 54,545), like everywhere else in the app.
///
/// Example from the business's own quotation:
///   14.5 × 39 (no depth), 8 nangs → 14.5 × 39 ÷ 144 = 3.927… × 8 = 31.4166… → 31.42 Sq. Ft.
///   31.42 × ₹300 = ₹9,426
/// </summary>
public static class QuotationMath
{
    public const decimal CubicInchesPerCubicFoot = 1728m;
    public const decimal SquareInchesPerSquareFoot = 144m;

    public static decimal SqFt(decimal length, decimal width, decimal? depth, int nangs)
    {
        var perPiece = depth is { } d
            ? length * width * d / CubicInchesPerCubicFoot
            : length * width / SquareInchesPerSquareFoot;
        return Money.Round(perPiece * nangs);
    }

    public static decimal Amount(decimal sqFt, decimal rate) =>
        Math.Round(sqFt * rate, 0, MidpointRounding.AwayFromZero);
}
