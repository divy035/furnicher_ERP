using System.Text.RegularExpressions;

namespace Furniture.Application.Common;

/// <summary>
/// Tidies free-text input before it is saved, so "  Ramesh   Kumar " and "Ramesh Kumar"
/// are stored the same way, and invisible control characters never reach the database.
/// </summary>
public static partial class TextInput
{
    /// <summary>Single-line text (names): trims and collapses repeated spaces. Empty → null.</summary>
    public static string? CleanLine(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        return Whitespace().Replace(value.Trim(), " ");
    }

    /// <summary>Multi-line text (address, notes): trims and keeps line breaks as "\n". Empty → null.</summary>
    public static string? CleanMultiline(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        return value.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
    }

    /// <summary>True if the text has control characters (other than line breaks/tabs when allowed).</summary>
    public static bool HasControlCharacters(string? value, bool allowLineBreaks = false) =>
        value is not null && value.Any(c => char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t'));

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
