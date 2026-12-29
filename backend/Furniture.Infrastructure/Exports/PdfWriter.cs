using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Furniture.Infrastructure.Exports;

/// <summary>
/// Writes PDFs with QuestPDF: the business letterhead (logo, name, owner, address, GSTIN), then the
/// document or the table. Tables repeat their header on every page; the footer shows "Page x of y".
///
/// Licence: QuestPDF's free Community licence is used (allowed for businesses with less than USD 1M
/// annual gross revenue; see docs/DEPLOYMENT.md). Fonts come from the computer (Arial, with Nirmala UI /
/// Segoe UI as fallback for Gujarati and Hindi names and the ₹ sign).
/// </summary>
internal static class PdfWriter
{
    private const string Brand = "#23807D";
    private const string BrandDark = "#1B6664";
    private const string BrandSoft = "#E6F4F3";
    private const string Muted = "#5F6B6B";
    private const string Line = "#D5DEDE";
    private const string Danger = "#B42318";

    static PdfWriter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        // A missing glyph (e.g. an unusual script in a customer name) must not stop the download.
        QuestPDF.Settings.ThrowOnMissingTextGlyphs = false;
        // QuestPDF 2026.9+ ignores installed fonts unless asked. The app runs on Windows (docs/DEPLOYMENT.md), which has
        // Arial, Nirmala UI (Gujarati, Hindi) and Segoe UI; these are Microsoft fonts, so they are used, not shipped.
        QuestPDF.Settings.UseSystemFonts = true;
        // If a computer lacks one of them, use another font instead of failing the download.
        QuestPDF.Settings.ThrowOnMissingFontFamilies = false;
    }

    public static byte[] Sheet(ExportSheet sheet, BusinessHeader business, string generatedOn)
    {
        var landscape = sheet.Columns.Count > 6;
        return QuestPDF.Fluent.Document.Create(container => container.Page(page =>
        {
            Setup(page, landscape);
            page.Content().Column(col =>
            {
                col.Spacing(6);
                col.Item().Element(c => Letterhead(c, business));
                col.Item().PaddingTop(4).Text(sheet.Title).FontSize(14).Bold().FontColor(BrandDark);
                foreach (var note in sheet.Notes)
                {
                    col.Item().Text(note).FontColor(Muted).Italic();
                }

                if (sheet.Summary.Count > 0)
                {
                    col.Item().PaddingVertical(4).Row(row =>
                    {
                        row.Spacing(6);
                        foreach (var (label, value, kind) in sheet.Summary)
                        {
                            row.RelativeItem().Background(BrandSoft).Padding(6).Column(box =>
                            {
                                box.Item().Text(label).FontSize(8).FontColor(Muted);
                                box.Item().Text(ExportText.Cell(value, kind)).FontSize(11).Bold();
                            });
                        }
                    });
                }

                col.Item().Element(c => Table(c, sheet.Columns, sheet.Rows, sheet.TotalsRow, sheet.EmptyText));

                if (sheet.Extra is { } extra)
                {
                    col.Item().PaddingTop(8).Text(extra.Heading).FontSize(11).Bold().FontColor(BrandDark);
                    col.Item().Element(c => Table(c, extra.Columns, extra.Rows, null, ""));
                }
            });
            Footer(page, generatedOn);
        })).GeneratePdf();
    }

    public static byte[] Document(ExportDocument doc, BusinessHeader business, string generatedOn) =>
        QuestPDF.Fluent.Document.Create(container => container.Page(page =>
        {
            Setup(page, landscape: false);
            page.Content().Column(col =>
            {
                col.Spacing(8);
                col.Item().Element(c => Letterhead(c, business));
                col.Item().Background(Brand).PaddingVertical(5).AlignCenter()
                    .Text(doc.Title).FontSize(14).Bold().FontColor(Colors.White).LetterSpacing(0.08f);

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(party =>
                    {
                        party.Item().Text(doc.PartyHeading).FontColor(Muted);
                        for (var i = 0; i < doc.PartyLines.Count; i++)
                        {
                            var text = party.Item().Text(doc.PartyLines[i]);
                            if (i == 0)
                            {
                                text.FontSize(12).Bold();
                            }
                        }
                    });
                    row.ConstantItem(190).Column(meta =>
                    {
                        foreach (var (label, value) in doc.Meta)
                        {
                            meta.Item().AlignRight().Text(t =>
                            {
                                t.Span(label + " ").Bold();
                                t.Span(value);
                            });
                        }
                    });
                });

                if (doc.Banner is { } banner)
                {
                    col.Item().Border(1).BorderColor(Danger).Padding(6).Text(banner).Bold().FontColor(Danger);
                }

                col.Item().Element(c => Table(c, doc.Columns, doc.Rows, null, ""));

                if (doc.Totals.Count > 0)
                {
                    col.Item().AlignRight().Width(230).Column(totals =>
                    {
                        foreach (var (label, amount, strong) in doc.Totals)
                        {
                            var value = doc.WholeRupeeTotals ? "₹ " + ExportText.WholeRupees(amount) : "₹ " + ExportText.Money(amount);
                            totals.Item().Background(strong ? BrandSoft : "#FFFFFF").PaddingVertical(3).PaddingHorizontal(6).Row(r =>
                            {
                                var left = r.RelativeItem().Text(label);
                                var right = r.RelativeItem().AlignRight().Text(value);
                                if (strong)
                                {
                                    left.Bold();
                                    right.Bold().FontSize(11);
                                }
                            });
                        }
                    });
                }

                if (doc.AmountInWords is { } words)
                {
                    col.Item().Text(t =>
                    {
                        t.Span("Amount in words: ").Bold();
                        t.Span(words);
                    });
                }

                if (doc.Notes.Count > 0)
                {
                    col.Item().PaddingTop(4).Text(doc.NotesHeading ?? "Notes").Bold().FontColor(BrandDark);
                    foreach (var note in doc.Notes)
                    {
                        col.Item().Row(r =>
                        {
                            r.ConstantItem(10).Text("•");
                            r.RelativeItem().Text(note);
                        });
                    }
                }

                col.Item().PaddingTop(30).AlignRight().Width(200).Column(sign =>
                {
                    sign.Item().AlignCenter().Text("For " + business.Name).Bold();
                    sign.Item().PaddingTop(28).BorderTop(0.75f).BorderColor(Muted).AlignCenter().Text("Authorised Signatory").FontColor(Muted);
                });

                foreach (var line in doc.FooterLines)
                {
                    col.Item().AlignCenter().Text(line).FontColor(Muted).Italic();
                }
            });
            Footer(page, generatedOn);
        })).GeneratePdf();

    // ---------------------------------------------------------------- pieces

    private static void Setup(PageDescriptor page, bool landscape)
    {
        page.Size(landscape ? PageSizes.A4.Landscape() : PageSizes.A4);
        page.Margin(28);
        page.PageColor(Colors.White);
        page.DefaultTextStyle(style => style.FontSize(9.5f).FontColor("#2E3B3B").FontFamily("Arial", "Nirmala UI", "Segoe UI"));
    }

    private static void Footer(PageDescriptor page, string generatedOn) =>
        page.Footer().PaddingTop(6).BorderTop(0.5f).BorderColor(Line).Row(row =>
        {
            row.RelativeItem().Text(generatedOn).FontSize(8).FontColor(Muted);
            row.RelativeItem().AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(8).FontColor(Muted));
                t.Span("Page ");
                t.CurrentPageNumber();
                t.Span(" of ");
                t.TotalPages();
            });
        });

    private static void Letterhead(IContainer container, BusinessHeader business) =>
        container.BorderBottom(2).BorderColor(Brand).PaddingBottom(6).Row(row =>
        {
            if (business.Logo is { } logo)
            {
                row.ConstantItem(70).Height(56).AlignMiddle().Element(c => Logo(c, logo, business.LogoIsSvg));
                row.ConstantItem(10);
            }
            row.RelativeItem().Column(col =>
            {
                col.Item().Text(business.Name).FontSize(18).Bold().FontColor(BrandDark);
                foreach (var line in new[] { business.OwnerLine, business.Tagline, business.Address, business.ContactLine })
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        col.Item().Text(line).FontColor(Muted);
                    }
                }
            });
        });

    private static void Logo(IContainer container, byte[] logo, bool isSvg)
    {
        if (isSvg)
        {
            container.Svg(System.Text.Encoding.UTF8.GetString(logo)).FitArea();
        }
        else
        {
            container.Image(logo).FitArea();
        }
    }

    private static void Table(IContainer container, IReadOnlyList<ExportColumn> columns, List<object?[]> rows,
        object?[]? totals, string emptyText)
    {
        if (rows.Count == 0 && emptyText.Length > 0)
        {
            container.PaddingVertical(10).Text(emptyText).Italic().FontColor(Muted);
            return;
        }

        container.Table(table =>
        {
            table.ColumnsDefinition(definition =>
            {
                foreach (var column in columns)
                {
                    definition.RelativeColumn(column.Width);
                }
            });

            table.Header(header =>
            {
                foreach (var column in columns)
                {
                    var cell = header.Cell().Background(Brand).PaddingVertical(4).PaddingHorizontal(4);
                    (column.AlignRight ? cell.AlignRight() : cell).Text(column.Header).Bold().FontColor(Colors.White).FontSize(9);
                }
            });

            for (var r = 0; r < rows.Count; r++)
            {
                string background = r % 2 == 1 ? "#F6FAFA" : "#FFFFFF";
                for (var c = 0; c < columns.Count; c++)
                {
                    var value = c < rows[r].Length ? rows[r][c] : null;
                    var cell = table.Cell().Background(background).BorderBottom(0.5f).BorderColor(Line).PaddingVertical(3).PaddingHorizontal(4);
                    (columns[c].AlignRight ? cell.AlignRight() : cell).Text(ExportText.Cell(value, columns[c].Kind));
                }
            }

            if (totals is not null)
            {
                for (var c = 0; c < columns.Count; c++)
                {
                    var value = c < totals.Length ? totals[c] : null;
                    var cell = table.Cell().Background(BrandSoft).PaddingVertical(4).PaddingHorizontal(4);
                    (columns[c].AlignRight ? cell.AlignRight() : cell).Text(ExportText.Cell(value, columns[c].Kind)).Bold();
                }
            }
        });
    }
}
