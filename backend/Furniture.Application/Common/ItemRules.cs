using System.Text.RegularExpressions;

namespace Furniture.Application.Common;

/// <summary>
/// How item codes (SKUs), units and quantities are cleaned up and checked, so "sofa-3s" and
/// "SOFA-3S" are the same item and "sq ft" and "SQ FT" are the same unit.
/// </summary>
public static partial class ItemRules
{
    public const int CodeMinLength = 2;
    public const int CodeMaxLength = 50;
    public const int UnitMaxLength = 20;
    public const int NameMinLength = 2;
    public const int NameMaxLength = 200;
    public const int DescriptionMaxLength = 1000;
    public const int CategoryNameMinLength = 2;
    public const int CategoryNameMaxLength = 100;

    /// <summary>Largest price accepted (₹99,99,99,999.99) — guards against typing an extra zero.</summary>
    public const decimal MaxPrice = 999_999_999.99m;
    /// <summary>Largest stock quantity in one entry. Quantities have at most 3 decimals (e.g. 12.375 sq ft).</summary>
    public const decimal MaxQuantity = 1_000_000m;
    public const int QuantityDecimals = 3;
    public static readonly DateOnly EarliestDate = new(2000, 1, 1);

    /// <summary>Code in its stored form: trimmed, upper-case, no inner spaces ("sofa 3s" → "SOFA-3S").</summary>
    public static string NormalizeCode(string? code) =>
        Regex.Replace((code ?? string.Empty).Trim(), @"\s+", "-").ToUpperInvariant();

    public static bool IsValidCode(string normalizedCode) =>
        normalizedCode.Length is >= CodeMinLength and <= CodeMaxLength && CodePattern().IsMatch(normalizedCode);

    /// <summary>Unit in its stored form: trimmed, single spaces, lower-case ("Sq  Ft" → "sq ft").</summary>
    public static string? NormalizeUnit(string? unit) => TextInput.CleanLine(unit)?.ToLowerInvariant();

    public static bool IsValidUnit(string? normalizedUnit) =>
        normalizedUnit is not null && normalizedUnit.Length <= UnitMaxLength && UnitPattern().IsMatch(normalizedUnit);

    public static bool HasAtMostDecimals(decimal value, int decimals) => decimal.Round(value, decimals) == value;

    /// <summary>Quantity as people write it: 12, 12.5, 12.375 (no trailing zeros).</summary>
    public static string FormatQuantity(decimal quantity) => quantity.ToString("0.###");

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9._/\-]*$")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^[a-z0-9][a-z0-9 ./]*$")]
    private static partial Regex UnitPattern();
}
