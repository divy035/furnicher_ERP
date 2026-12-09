using System.Globalization;

namespace Furniture.Application.Common;

/// <summary>Formats money the Indian way: ₹1,00,000.00 (lakh grouping, 2 decimals).</summary>
public static class Rupees
{
    private static readonly CultureInfo IndianCulture = CultureInfo.GetCultureInfo("en-IN");

    public static string Format(decimal amount) =>
        (amount < 0 ? "-₹" : "₹") + Math.Abs(amount).ToString("N2", IndianCulture);
}
