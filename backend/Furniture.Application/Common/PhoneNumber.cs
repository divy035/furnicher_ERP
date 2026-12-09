using System.Text;

namespace Furniture.Application.Common;

/// <summary>
/// Cleans up phone numbers so the same number is always stored the same way.
/// That makes search and the "this phone already belongs to customer C-00007" check reliable.
///
/// Accepted (spaces, dashes, dots and brackets are ignored):
///   98765 43210, 098765-43210, +91 98765 43210, 919876543210 → 9876543210  (Indian mobile)
///   011-2345 6789, 0141 2345678                               → 01123456789 (landline with STD code)
///   +44 20 7946 0958                                          → +442079460958 (other countries)
/// </summary>
public static class PhoneNumber
{
    public const string FormatHint =
        "Enter a 10-digit mobile number (e.g. 98765 43210), a landline with STD code (e.g. 011 2345 6789), " +
        "or an international number starting with + (e.g. +44 20 7946 0958).";

    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(input) || input.Length > 30)
        {
            return false;
        }

        var digits = new StringBuilder();
        var hasPlus = false;
        foreach (var c in input.Trim())
        {
            if (char.IsAsciiDigit(c))
            {
                digits.Append(c);
            }
            else if (c == '+' && digits.Length == 0 && !hasPlus)
            {
                hasPlus = true;
            }
            else if (c is not (' ' or '-' or '.' or '(' or ')'))
            {
                return false; // letters or other symbols
            }
        }

        var d = digits.ToString();

        // Indian mobile written with country code: +91 / 91 + 10 digits starting 6-9.
        if (d.Length == 12 && d.StartsWith("91", StringComparison.Ordinal) && IsMobileStart(d[2]))
        {
            normalized = d[2..];
            return true;
        }

        if (hasPlus)
        {
            // Any other international number (E.164 allows up to 15 digits).
            if (d.Length is < 8 or > 15 || d[0] == '0')
            {
                return false;
            }
            normalized = "+" + d;
            return true;
        }

        // Mobile written with a leading 0: 0 98765 43210.
        if (d.Length == 11 && d[0] == '0' && IsMobileStart(d[1]))
        {
            normalized = d[1..];
            return true;
        }

        // Indian mobile: 10 digits starting 6-9.
        if (d.Length == 10 && IsMobileStart(d[0]))
        {
            normalized = d;
            return true;
        }

        // Landline with STD code: 0 + 9 to 11 digits (e.g. 011 2345 6789).
        if (d.Length is >= 10 and <= 12 && d[0] == '0')
        {
            normalized = d;
            return true;
        }

        return false;
    }

    private static bool IsMobileStart(char c) => c is >= '6' and <= '9';
}
