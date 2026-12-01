namespace Furniture.Domain.Common;

/// <summary>
/// Currency rule for the whole application.
/// - All money is stored as <see cref="decimal"/> (never float/double, which cause rounding errors).
/// - Currency: Indian Rupee (INR, ₹).
/// - Amounts are kept to 2 decimal places (paise).
/// - Rounding: "half away from zero" — ₹2.345 → ₹2.35 and −₹2.345 → −₹2.35.
///   This matches everyday commercial rounding (C# default "banker's rounding" would give ₹2.34).
/// </summary>
public static class Money
{
    public const string CurrencyCode = "INR";
    public const int DecimalPlaces = 2;

    /// <summary>Rounds an amount to paise using the documented rule.</summary>
    public static decimal Round(decimal amount) =>
        Math.Round(amount, DecimalPlaces, MidpointRounding.AwayFromZero);
}
