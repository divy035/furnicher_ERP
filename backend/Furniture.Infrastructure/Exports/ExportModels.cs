namespace Furniture.Infrastructure.Exports;

/// <summary>How a cell is written: Excel gets real numbers and dates, the PDF gets Indian-formatted text.</summary>
internal enum CellKind { Text, Integer, Quantity, Money, WholeRupees, Date }

/// <param name="Width">Relative column width in the PDF.</param>
internal sealed record ExportColumn(string Header, CellKind Kind, float Width = 1f)
{
    public bool AlignRight => Kind is not (CellKind.Text or CellKind.Date);
}

/// <summary>The business shown at the top of every file (from Business details + the business's logo).</summary>
internal sealed record BusinessHeader(
    string Name,
    string? OwnerLine,
    string? Tagline,
    string? Address,
    string? ContactLine,
    byte[]? Logo,
    bool LogoIsSvg);

/// <summary>A list or report: a title, the filters used, a few totals, and one table.</summary>
internal sealed class ExportSheet
{
    public required string Title { get; init; }
    public required string FileStem { get; init; }
    public List<string> Notes { get; } = [];
    public List<(string Label, object? Value, CellKind Kind)> Summary { get; } = [];
    public required IReadOnlyList<ExportColumn> Columns { get; init; }
    public List<object?[]> Rows { get; } = [];
    public object?[]? TotalsRow { get; set; }
    public string EmptyText { get; init; } = "Nothing to show for these filters.";
    /// <summary>A second, smaller table under the first (e.g. receipts by payment mode).</summary>
    public (string Heading, IReadOnlyList<ExportColumn> Columns, List<object?[]> Rows)? Extra { get; set; }
}

/// <summary>One invoice, receipt or quotation, laid out like the printed one.</summary>
internal sealed class ExportDocument
{
    /// <summary>"INVOICE", "PAYMENT RECEIPT", "QUOTATION".</summary>
    public required string Title { get; init; }
    public required string FileStem { get; init; }
    public required string PartyHeading { get; init; }
    public List<string> PartyLines { get; } = [];
    /// <summary>Number, date, status … shown on the right, opposite the party.</summary>
    public List<(string Label, string Value)> Meta { get; } = [];
    /// <summary>A red line such as "CANCELLED on 20-12-2026. Reason: …".</summary>
    public string? Banner { get; init; }
    public required IReadOnlyList<ExportColumn> Columns { get; init; }
    public List<object?[]> Rows { get; } = [];
    public List<(string Label, decimal Amount, bool Strong)> Totals { get; } = [];
    /// <summary>Quotations show whole rupees, like the business's own quotation.</summary>
    public bool WholeRupeeTotals { get; init; }
    public string? AmountInWords { get; init; }
    public string? NotesHeading { get; init; }
    public List<string> Notes { get; } = [];
    public List<string> FooterLines { get; } = [];
}
