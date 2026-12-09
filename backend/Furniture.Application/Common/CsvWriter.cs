using System.Globalization;
using System.Text;

namespace Furniture.Application.Common;

/// <summary>
/// Builds a CSV file safely.
///
///   - Text that starts with = + - @ (or a tab / carriage return) is prefixed with a single quote, so Excel
///     and Google Sheets show it as plain text and never run it as a formula (CSV / formula injection:
///     a customer named "=HYPERLINK(...)" must not become a live formula in the owner's spreadsheet).
///   - Cells with a comma, quote or line break are wrapped in quotes, and quotes are doubled.
///   - Money has 2 decimals with a dot, dates are yyyy-MM-dd, so the file reads the same on any computer.
///   - Lines end with CRLF and the file starts with a UTF-8 byte-order mark, so Excel shows ₹ and Hindi names correctly.
/// Numbers are written as numbers (a negative advance balance stays "-500.00"); only TEXT is neutralised.
/// </summary>
public sealed class CsvWriter
{
    private static readonly UTF8Encoding Utf8WithBom = new(encoderShouldEmitUTF8Identifier: true);
    private readonly StringBuilder _text = new();

    /// <summary>Adds one row. string → text, decimal → money (2 decimals), DateOnly → yyyy-MM-dd, null → empty.</summary>
    public CsvWriter Row(params object?[] cells)
    {
        _text.AppendJoin(',', cells.Select(Format));
        _text.Append("\r\n");
        return this;
    }

    public byte[] ToBytes()
    {
        var content = Utf8WithBom.GetBytes(_text.ToString());
        return [.. Utf8WithBom.GetPreamble(), .. content];
    }

    public static string Format(object? cell) => cell switch
    {
        null => string.Empty,
        string text => Text(text),
        decimal money => money.ToString("0.00", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime time => time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        bool flag => flag ? "Yes" : "No",
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
        _ => Text(cell.ToString())
    };

    /// <summary>One text cell: formula-neutralised, then quoted if needed.</summary>
    public static string Text(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var text = value;
        var firstVisible = text.TrimStart(' ');
        var startsLikeFormula = firstVisible.Length > 0 && firstVisible[0] is '=' or '+' or '-' or '@' or '\t' or '\r';
        if (startsLikeFormula || text[0] is '\t' or '\r')
        {
            text = "'" + text;
        }

        var needsQuotes = text.AsSpan().IndexOfAny(",\"\r\n") >= 0 || text[0] == ' ' || text[^1] == ' ';
        return needsQuotes ? "\"" + text.Replace("\"", "\"\"") + "\"" : text;
    }
}
