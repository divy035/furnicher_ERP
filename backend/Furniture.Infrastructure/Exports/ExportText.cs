using System.Globalization;
using Furniture.Domain.Enums;

namespace Furniture.Infrastructure.Exports;

/// <summary>Number, date and label formats shared by the Excel and PDF writers (Indian grouping: 1,00,000.00).</summary>
internal static class ExportText
{
    private static readonly CultureInfo Indian = CultureInfo.GetCultureInfo("en-IN");

    public static string Money(decimal amount) => amount.ToString("N2", Indian);

    public static string WholeRupees(decimal amount) =>
        Math.Round(amount, 0, MidpointRounding.AwayFromZero).ToString("N0", Indian);

    public static string Quantity(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    public static string Date(DateOnly date) => date.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);

    public static string FileDate(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Mode(PaymentMode mode) => mode switch
    {
        PaymentMode.BankTransfer => "Bank transfer",
        PaymentMode.Upi => "UPI",
        _ => mode.ToString()
    };

    /// <summary>A cell as PDF text.</summary>
    public static string Cell(object? value, CellKind kind) => value switch
    {
        null => "",
        decimal d when kind == CellKind.WholeRupees => WholeRupees(d),
        decimal d when kind == CellKind.Money => Money(d),
        decimal d => Quantity(d),
        DateOnly date => Date(date),
        bool flag => flag ? "Yes" : "No",
        int i => i.ToString(Indian),
        _ => value.ToString() ?? ""
    };

    /// <summary>Only letters, digits, "-" and "_" in a download name (no path tricks, no quotes in the header).</summary>
    public static string SafeFileStem(string stem)
    {
        var chars = stem.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray();
        var cleaned = new string(chars).Trim('-');
        return cleaned.Length == 0 ? "export" : cleaned[..Math.Min(cleaned.Length, 80)];
    }
}
