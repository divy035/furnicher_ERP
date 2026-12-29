using ClosedXML.Excel;

namespace Furniture.Infrastructure.Exports;

/// <summary>
/// Writes .xlsx files with ClosedXML.
///
/// Safety: every text value is stored as a TEXT cell, never as a formula, so a customer named
/// "=HYPERLINK(...)" stays plain text when the owner opens the file (no formula injection). Money and
/// quantities are real numbers (so Excel can add them up) and dates are real dates.
/// </summary>
internal static class ExcelWriter
{
    private const string MoneyFormat = "#,##0.00";
    private const string WholeFormat = "#,##0";
    private const string DateFormat = "dd-mm-yyyy";
    private static readonly XLColor Brand = XLColor.FromHtml("#23807D");
    private static readonly XLColor BrandSoft = XLColor.FromHtml("#E6F4F3");

    /// <summary>Above this many rows, column widths are measured on the first rows only (keeps big files fast).</summary>
    private const int MeasureRows = 500;

    public static byte[] Sheet(ExportSheet sheet, BusinessHeader business)
    {
        using var workbook = NewWorkbook(sheet.Title);
        var ws = workbook.Worksheets.Add(SheetName(sheet.Title));
        var row = WriteBusiness(ws, business, sheet.Columns.Count);

        Text(ws.Cell(row, 1), sheet.Title).Style.Font.SetBold().Font.SetFontSize(13);
        row++;
        foreach (var note in sheet.Notes)
        {
            Text(ws.Cell(row++, 1), note).Style.Font.SetItalic();
        }
        if (sheet.Summary.Count > 0)
        {
            row++;
            foreach (var (label, value, kind) in sheet.Summary)
            {
                Text(ws.Cell(row, 1), label).Style.Font.SetBold();
                Value(ws.Cell(row, 2), value, kind);
                row++;
            }
        }
        row++;

        var tableStart = row;
        row = WriteTable(ws, row, sheet.Columns, sheet.Rows, sheet.TotalsRow, sheet.EmptyText, freeze: true);

        if (sheet.Extra is { } extra)
        {
            row++;
            Text(ws.Cell(row++, 1), extra.Heading).Style.Font.SetBold().Font.SetFontSize(12);
            WriteTable(ws, row, extra.Columns, extra.Rows, null, "", freeze: false);
        }

        Fit(ws, Math.Max(sheet.Columns.Count, sheet.Extra?.Columns.Count ?? 0), tableStart);
        ws.PageSetup.PageOrientation = sheet.Columns.Count > 6 ? XLPageOrientation.Landscape : XLPageOrientation.Portrait;
        ws.PageSetup.FitToPages(1, 0);
        return Save(workbook);
    }

    public static byte[] Document(ExportDocument doc, BusinessHeader business)
    {
        using var workbook = NewWorkbook(doc.Title);
        var ws = workbook.Worksheets.Add(SheetName(doc.Title));
        var columns = doc.Columns.Count;
        var row = WriteBusiness(ws, business, columns);

        var title = Text(ws.Cell(row, 1), doc.Title);
        title.Style.Font.SetBold().Font.SetFontSize(14).Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Brand)
            .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(row, 1, row, columns).Merge();
        row += 2;

        // Party on the left, number/date on the right (last two columns).
        var start = row;
        Text(ws.Cell(row++, 1), doc.PartyHeading).Style.Font.SetBold();
        foreach (var line in doc.PartyLines)
        {
            Text(ws.Cell(row++, 1), line);
        }
        var metaRow = start;
        foreach (var (label, value) in doc.Meta)
        {
            Text(ws.Cell(metaRow, columns - 1), label).Style.Font.SetBold();
            Text(ws.Cell(metaRow, columns), value);
            metaRow++;
        }
        row = Math.Max(row, metaRow) + 1;

        if (doc.Banner is { } banner)
        {
            Text(ws.Cell(row, 1), banner).Style.Font.SetBold().Font.SetFontColor(XLColor.FromHtml("#B42318"));
            row += 2;
        }

        var tableStart = row;
        row = WriteTable(ws, row, doc.Columns, doc.Rows, null, "", freeze: false);

        foreach (var (label, amount, strong) in doc.Totals)
        {
            var labelCell = Text(ws.Cell(row, columns - 1), label);
            labelCell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
            var valueCell = ws.Cell(row, columns);
            valueCell.Value = (double)amount;
            valueCell.Style.NumberFormat.Format = doc.WholeRupeeTotals ? WholeFormat : MoneyFormat;
            if (strong)
            {
                labelCell.Style.Font.SetBold();
                valueCell.Style.Font.SetBold().Fill.SetBackgroundColor(BrandSoft);
            }
            row++;
        }

        if (doc.AmountInWords is { } words)
        {
            row++;
            Text(ws.Cell(row, 1), "Amount in words:").Style.Font.SetBold();
            Text(ws.Cell(row, 2), words);
            row++;
        }

        if (doc.Notes.Count > 0)
        {
            row++;
            Text(ws.Cell(row++, 1), doc.NotesHeading ?? "Notes").Style.Font.SetBold();
            foreach (var note in doc.Notes)
            {
                Text(ws.Cell(row++, 1), note);
            }
        }

        if (doc.FooterLines.Count > 0)
        {
            row++;
            foreach (var line in doc.FooterLines)
            {
                Text(ws.Cell(row++, 1), line).Style.Font.SetItalic();
            }
        }

        Fit(ws, columns, tableStart);
        ws.PageSetup.FitToPages(1, 0);
        return Save(workbook);
    }

    // ---------------------------------------------------------------- pieces

    private static XLWorkbook NewWorkbook(string title)
    {
        var workbook = new XLWorkbook();
        workbook.Properties.Title = title;
        workbook.Properties.Author = "Furniture Khata";
        return workbook;
    }

    private static int WriteBusiness(IXLWorksheet ws, BusinessHeader business, int columns)
    {
        var row = 1;
        Text(ws.Cell(row++, 1), business.Name).Style.Font.SetBold().Font.SetFontSize(16).Font.SetFontColor(Brand);
        foreach (var line in new[] { business.OwnerLine, business.Tagline, business.Address?.Replace("\n", ", "), business.ContactLine })
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                Text(ws.Cell(row++, 1), line);
            }
        }
        ws.Range(1, 1, row - 1, Math.Max(columns, 1)).Style.Alignment.SetWrapText(false);
        return row + 1;
    }

    private static int WriteTable(IXLWorksheet ws, int row, IReadOnlyList<ExportColumn> columns, List<object?[]> rows,
        object?[]? totals, string emptyText, bool freeze)
    {
        var headerRow = row;
        for (var c = 0; c < columns.Count; c++)
        {
            var cell = Text(ws.Cell(row, c + 1), columns[c].Header);
            cell.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(Brand);
            if (columns[c].AlignRight)
            {
                cell.Style.Alignment.SetHorizontal(XLAlignmentHorizontalValues.Right);
            }
        }
        row++;

        if (rows.Count == 0 && emptyText.Length > 0)
        {
            Text(ws.Cell(row++, 1), emptyText).Style.Font.SetItalic();
        }

        foreach (var values in rows)
        {
            for (var c = 0; c < columns.Count; c++)
            {
                Value(ws.Cell(row, c + 1), c < values.Length ? values[c] : null, columns[c].Kind);
            }
            row++;
        }

        if (totals is not null)
        {
            for (var c = 0; c < columns.Count; c++)
            {
                var cell = ws.Cell(row, c + 1);
                Value(cell, c < totals.Length ? totals[c] : null, columns[c].Kind);
                cell.Style.Font.SetBold().Fill.SetBackgroundColor(BrandSoft);
            }
            row++;
        }

        if (rows.Count > 0)
        {
            ws.Range(headerRow, 1, headerRow + rows.Count, columns.Count).SetAutoFilter();
        }
        if (freeze)
        {
            ws.SheetView.FreezeRows(headerRow);
        }
        return row;
    }

    /// <summary>Text is ALWAYS stored as text (never parsed as a formula or number).</summary>
    private static IXLCell Text(IXLCell cell, string text)
    {
        cell.SetValue(text);
        cell.Style.NumberFormat.Format = "@";
        return cell;
    }

    private static void Value(IXLCell cell, object? value, CellKind kind)
    {
        switch (value)
        {
            case null:
                return;
            case decimal number:
                cell.SetValue((double)number);
                cell.Style.NumberFormat.Format = kind switch
                {
                    CellKind.Money => MoneyFormat,
                    CellKind.WholeRupees => WholeFormat,
                    _ => "0.###"
                };
                return;
            case int whole:
                cell.SetValue(whole);
                return;
            case DateOnly date:
                cell.SetValue(date.ToDateTime(TimeOnly.MinValue));
                cell.Style.NumberFormat.Format = DateFormat;
                return;
            case bool flag:
                Text(cell, flag ? "Yes" : "No");
                return;
            default:
                Text(cell, value.ToString() ?? "");
                return;
        }
    }

    /// <summary>Widths follow the table (from its header row), not the long business / note lines above it.</summary>
    private static void Fit(IXLWorksheet ws, int columns, int fromRow)
    {
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var c = 1; c <= columns; c++)
        {
            var column = ws.Column(c);
            column.AdjustToContents(fromRow, Math.Min(last, fromRow + MeasureRows));
            column.Width = Math.Clamp(column.Width, 8, 60);
        }
    }

    private static string SheetName(string title)
    {
        var name = new string(title.Where(ch => ch is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\')).ToArray()).Trim();
        return name.Length == 0 ? "Sheet1" : name[..Math.Min(name.Length, 31)];
    }

    private static byte[] Save(XLWorkbook workbook)
    {
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
