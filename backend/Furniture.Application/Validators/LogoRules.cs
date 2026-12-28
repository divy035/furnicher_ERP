using System.Text;
using System.Text.RegularExpressions;

namespace Furniture.Application.Validators;

/// <summary>
/// What a business logo may be. The type is decided from the file's CONTENT (its first bytes),
/// never from its name or the browser's claim. SVG is allowed (logos are often SVG) but only a
/// plain picture: anything that could run code or load something from elsewhere is refused.
/// </summary>
public static partial class LogoRules
{
    public const int MaxBytes = 512 * 1024;
    public const string Hint = "Logo must be a PNG, JPG, WEBP or SVG image of at most 512 KB.";

    /// <summary>The real content type of an allowed logo, or null when it is not an allowed image.</summary>
    public static string? DetectContentType(ReadOnlySpan<byte> data)
    {
        if (data.Length is 0 or > MaxBytes)
        {
            return null;
        }
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }
        if (data.Length > 12 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }
        return IsSafeSvg(data) ? "image/svg+xml" : null;
    }

    /// <summary>True for an SVG picture with no scripts, event handlers, embedded pages or outside links.</summary>
    public static bool IsSafeSvg(ReadOnlySpan<byte> data)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(data).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
        if (!(text.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) || text.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase)) ||
            !text.Contains("<svg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return !UnsafeSvg().IsMatch(text);
    }

    // <script>, <foreignObject> (HTML inside SVG), frames/objects, <!ENTITY> (XML tricks), on...= event handlers,
    // javascript: URLs, and href/src pointing anywhere except inside the file (#id) or to an embedded image.
    [GeneratedRegex(
        @"<\s*script|<\s*foreignObject|<\s*iframe|<\s*embed|<\s*object|<!ENTITY|<!DOCTYPE|\son[a-z]+\s*=|javascript\s*:|(?:href|src)\s*=\s*[""'](?!#|data:image/(?:png|jpeg|webp);base64,)|@import|url\(\s*[""']?(?!#)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnsafeSvg();
}
