namespace Furniture.Application.Common;

/// <summary>
/// Rupees in words the Indian way (thousand, lakh, crore), exactly like the app's printed quotation
/// (frontend lib/amountInWords.ts):
///   235527 → "Rupees Two Lakh Thirty Five Thousand Five Hundred Twenty Seven Only"
///   10.50  → "Rupees Ten and Fifty Paise Only"
/// </summary>
public static class AmountInWords
{
    private static readonly string[] Ones =
    [
        "", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten",
        "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
    ];

    private static readonly string[] Tens = ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];

    public static string Rupees(decimal amount)
    {
        var totalPaise = (long)Math.Round(Math.Abs(amount) * 100m, MidpointRounding.AwayFromZero);
        var rupees = totalPaise / 100;
        var paise = (int)(totalPaise % 100);
        var paiseText = paise > 0 ? $" and {TwoDigits(paise)} Paise" : "";
        return $"Rupees {Number(rupees)}{paiseText} Only";
    }

    /// <summary>Whole number in words, Indian grouping. 0 → "Zero".</summary>
    public static string Number(long value)
    {
        var n = Math.Abs(value);
        if (n == 0)
        {
            return "Zero";
        }
        var crore = n / 10_000_000;
        n %= 10_000_000;
        var lakh = (int)(n / 100_000);
        n %= 100_000;
        var thousand = (int)(n / 1000);
        var rest = (int)(n % 1000);

        var parts = new List<string>();
        if (crore > 0)
        {
            parts.Add($"{Number(crore)} Crore"); // above 99 crore the crore part itself uses lakh/thousand
        }
        if (lakh > 0)
        {
            parts.Add($"{TwoDigits(lakh)} Lakh");
        }
        if (thousand > 0)
        {
            parts.Add($"{TwoDigits(thousand)} Thousand");
        }
        if (rest > 0)
        {
            parts.Add(ThreeDigits(rest));
        }
        return string.Join(' ', parts);
    }

    private static string TwoDigits(int n)
    {
        if (n < 20)
        {
            return Ones[n];
        }
        var ones = Ones[n % 10];
        return ones.Length > 0 ? $"{Tens[n / 10]} {ones}" : Tens[n / 10];
    }

    private static string ThreeDigits(int n)
    {
        var hundred = n / 100;
        var rest = n % 100;
        return string.Join(' ', new[] { hundred > 0 ? $"{Ones[hundred]} Hundred" : "", rest > 0 ? TwoDigits(rest) : "" }
            .Where(part => part.Length > 0));
    }
}
