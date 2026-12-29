namespace Furniture.Application.DTOs.Exports;

/// <summary>The two download formats: an Excel workbook (.xlsx) or a PDF.</summary>
public enum ExportFormat { Xlsx, Pdf }

/// <summary>A finished download: file name, MIME type and bytes.</summary>
public sealed record ExportFile(string FileName, string ContentType, byte[] Content);

public static class ExportFormats
{
    public const string XlsxContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string PdfContentType = "application/pdf";

    /// <summary>Route constraint for "…/export.xlsx" and "…/export.pdf" (anything else is 404).</summary>
    public const string RouteConstraint = "regex(^(xlsx|pdf)$)";

    public static ExportFormat Parse(string extension) =>
        extension.Equals("pdf", StringComparison.OrdinalIgnoreCase) ? ExportFormat.Pdf : ExportFormat.Xlsx;

    public static string Extension(ExportFormat format) => format == ExportFormat.Pdf ? "pdf" : "xlsx";

    public static string ContentType(ExportFormat format) => format == ExportFormat.Pdf ? PdfContentType : XlsxContentType;
}
