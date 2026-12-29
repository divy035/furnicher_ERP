using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Exports;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Reports;
using Furniture.Application.DTOs.Sales;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Domain.Enums;

namespace Furniture.Infrastructure.Exports;

/// <summary>
/// Builds the Excel / PDF downloads. All data comes from the same services the screens use (same rules,
/// same business filter, same totals), so a file never shows anything the screen would not.
/// Whole lists and reports are capped at <see cref="ReportRules.MaxExportRows"/> rows and audited.
/// </summary>
public sealed class ExportService(
    ISaleService sales,
    IPaymentService payments,
    IQuotationService quotations,
    IReportService reports,
    IBusinessProfileService businessProfile,
    ITenantAdminService tenants,
    ITenantContext tenantContext,
    IAuditLogger audit,
    TimeProvider clock) : IExportService
{
    /// <summary>Rows fetched per round trip when a whole list is exported.</summary>
    private const int BatchSize = 1000;

    // ---------------------------------------------------------------- one document

    public async Task<ExportFile> InvoiceAsync(Guid saleId, ExportFormat format, CancellationToken cancellationToken)
    {
        var sale = await sales.GetAsync(saleId, cancellationToken);
        var cancelled = sale.Status == SaleStatus.Cancelled;

        var doc = new ExportDocument
        {
            Title = "INVOICE",
            FileStem = sale.InvoiceNumber,
            PartyHeading = "Bill to",
            Banner = cancelled
                ? $"CANCELLED{(sale.CancellationDate is { } d ? " on " + ExportText.Date(d) : "")}. Reason: {sale.CancellationReason}. " +
                  "This invoice is kept on record only; the khata has an equal credit."
                : null,
            Columns =
            [
                new("#", CellKind.Integer, 0.4f), new("Item", CellKind.Text, 3.2f), new("Qty", CellKind.Quantity, 0.8f),
                new("Unit", CellKind.Text, 0.7f), new("Price (₹)", CellKind.Money, 1.2f), new("Discount (₹)", CellKind.Money, 1.1f),
                new("Amount (₹)", CellKind.Money, 1.3f)
            ],
            AmountInWords = AmountInWords.Rupees(sale.GrandTotal),
            NotesHeading = "Notes"
        };
        doc.PartyLines.Add(sale.Customer.Name);
        doc.PartyLines.Add("Customer code: " + sale.Customer.Code);
        if (!string.IsNullOrWhiteSpace(sale.Customer.Phone))
        {
            doc.PartyLines.Add("Mobile: " + sale.Customer.Phone);
        }
        doc.Meta.Add(("Invoice No.:", sale.InvoiceNumber));
        doc.Meta.Add(("Date:", ExportText.Date(sale.InvoiceDate)));
        doc.Meta.Add(("Status:", cancelled ? "Cancelled" : "Active"));
        foreach (var line in sale.Lines)
        {
            var item = line.ItemCode is { Length: > 0 } code ? $"{line.ItemName} ({code})" : line.ItemName;
            doc.Rows.Add([line.LineNumber, item, line.Quantity, line.Unit, line.UnitPrice, line.DiscountAmount, line.LineTotal]);
        }
        doc.Totals.Add(("Sub-total", sale.SubTotal, false));
        if (sale.DiscountTotal != 0)
        {
            doc.Totals.Add(("Discount", -sale.DiscountTotal, false));
        }
        if (sale.TaxTotal != 0)
        {
            doc.Totals.Add(("Tax", sale.TaxTotal, false));
        }
        doc.Totals.Add(("Grand total", sale.GrandTotal, true));
        if (!string.IsNullOrWhiteSpace(sale.Notes))
        {
            doc.Notes.AddRange(Lines(sale.Notes));
        }

        return await DocumentFileAsync(doc, format, cancellationToken);
    }

    public async Task<ExportFile> ReceiptAsync(Guid paymentId, ExportFormat format, CancellationToken cancellationToken)
    {
        var payment = await payments.GetAsync(paymentId, cancellationToken);
        var reversed = payment.Status == PaymentStatus.Reversed;

        var doc = new ExportDocument
        {
            Title = "PAYMENT RECEIPT",
            FileStem = payment.ReceiptNumber,
            PartyHeading = "Received from",
            Banner = reversed
                ? $"REVERSED{(payment.ReversalDate is { } d ? " on " + ExportText.Date(d) : "")}. Reason: {payment.ReversalReason}. " +
                  "This payment no longer counts as received."
                : null,
            Columns = [new("Description", CellKind.Text, 4f), new("Reference", CellKind.Text, 2f), new("Amount (₹)", CellKind.Money, 1.4f)],
            AmountInWords = AmountInWords.Rupees(payment.Amount),
            NotesHeading = "Notes"
        };
        doc.PartyLines.Add(payment.Customer.Name);
        doc.PartyLines.Add("Customer code: " + payment.Customer.Code);
        if (!string.IsNullOrWhiteSpace(payment.Customer.Phone))
        {
            doc.PartyLines.Add("Mobile: " + payment.Customer.Phone);
        }
        doc.Meta.Add(("Receipt No.:", payment.ReceiptNumber));
        doc.Meta.Add(("Date:", ExportText.Date(payment.PaymentDate)));
        doc.Meta.Add(("Paid by:", ExportText.Mode(payment.Mode)));
        doc.Meta.Add(("Status:", reversed ? "Reversed" : "Active"));
        doc.Rows.Add(["Payment received by " + ExportText.Mode(payment.Mode), payment.ReferenceNumber, payment.Amount]);
        doc.Totals.Add(("Amount received", payment.Amount, true));
        if (!string.IsNullOrWhiteSpace(payment.Notes))
        {
            doc.Notes.AddRange(Lines(payment.Notes));
        }
        doc.FooterLines.Add(BalanceLine(payment.CustomerBalance));

        return await DocumentFileAsync(doc, format, cancellationToken);
    }

    public async Task<ExportFile> QuotationAsync(Guid quotationId, ExportFormat format, CancellationToken cancellationToken)
    {
        var q = await quotations.GetAsync(quotationId, cancellationToken);
        var business = await businessProfile.GetAsync(cancellationToken);

        var doc = new ExportDocument
        {
            Title = "QUOTATION",
            FileStem = q.QuotationNumber,
            PartyHeading = "To,",
            Columns =
            [
                new("No.", CellKind.Integer, 0.5f), new("Item Description", CellKind.Text, 3f), new("Size (inch) L × W × D", CellKind.Text, 1.7f),
                new("Nangs", CellKind.Integer, 0.7f), new("Sq. Ft.", CellKind.Money, 0.9f), new("Rate (₹)", CellKind.Money, 0.9f),
                new("Amount (₹)", CellKind.WholeRupees, 1.1f)
            ],
            WholeRupeeTotals = true,
            AmountInWords = AmountInWords.Rupees(q.GrandTotal),
            NotesHeading = "Terms & Conditions"
        };
        doc.PartyLines.Add(q.ToName);
        if (!string.IsNullOrWhiteSpace(q.ToAddress))
        {
            doc.PartyLines.AddRange(Lines(q.ToAddress));
        }
        if (!string.IsNullOrWhiteSpace(q.ToPhone))
        {
            doc.PartyLines.Add("Mobile: " + q.ToPhone);
        }
        doc.Meta.Add(("Date:", ExportText.Date(q.QuotationDate)));
        doc.Meta.Add(("No.:", q.QuotationNumber));
        foreach (var line in q.Lines)
        {
            var size = string.Join(" × ", new[] { line.LengthInch, line.WidthInch, line.DepthInch }
                .Where(v => v is not null).Select(v => ExportText.Quantity(v!.Value)));
            doc.Rows.Add([line.LineNumber, line.Description, size, line.Nangs, line.SqFt, line.Rate, line.Amount]);
        }
        doc.Totals.Add(("Grand Total", q.GrandTotal, true));
        if (!string.IsNullOrWhiteSpace(q.Terms))
        {
            doc.Notes.AddRange(Lines(q.Terms));
        }
        doc.FooterLines.Add("Thank you for your business — " + business.BusinessName);

        return await DocumentFileAsync(doc, format, cancellationToken);
    }

    // ---------------------------------------------------------------- whole lists (Admin, audited)

    public async Task<ExportFile> InvoiceListAsync(SaleListQuery query, ExportFormat format, CancellationToken cancellationToken)
    {
        var rows = await AllPagesAsync(page => sales.ListAsync(Paged(query, page), cancellationToken));

        var sheet = new ExportSheet
        {
            Title = "Invoices",
            FileStem = $"invoices-{Today()}",
            Columns =
            [
                new("Invoice", CellKind.Text, 1.2f), new("Date", CellKind.Date, 1f), new("Customer code", CellKind.Text, 1f),
                new("Customer", CellKind.Text, 2.6f), new("Items", CellKind.Integer, 0.6f), new("Status", CellKind.Text, 0.9f),
                new("Total (₹)", CellKind.Money, 1.2f)
            ]
        };
        AddListNotes(sheet, query.Search, SearchInLabel(query.SearchIn), query.From, query.To, query.Status == SaleStatusFilter.All ? null : query.Status.ToString(),
            query.CustomerId);
        foreach (var s in rows)
        {
            sheet.Rows.Add([s.InvoiceNumber, s.InvoiceDate, s.CustomerCode, s.CustomerName, s.LineCount, s.Status.ToString(), s.GrandTotal]);
        }
        var active = rows.Where(s => s.Status == SaleStatus.Active).ToList();
        sheet.Summary.Add(("Invoices", rows.Count, CellKind.Integer));
        sheet.Summary.Add(("Total of active invoices", active.Sum(s => s.GrandTotal), CellKind.Money));
        sheet.TotalsRow = ["Total (active)", null, null, null, active.Sum(s => s.LineCount), null, active.Sum(s => s.GrandTotal)];

        return await SheetFileAsync(sheet, format, "invoices", rows.Count, cancellationToken);
    }

    public async Task<ExportFile> ReceiptListAsync(PaymentListQuery query, ExportFormat format, CancellationToken cancellationToken)
    {
        var rows = await AllPagesAsync(page => payments.ListAsync(Paged(query, page), cancellationToken));

        var sheet = new ExportSheet
        {
            Title = "Receipts",
            FileStem = $"receipts-{Today()}",
            Columns =
            [
                new("Receipt", CellKind.Text, 1.2f), new("Date", CellKind.Date, 1f), new("Customer code", CellKind.Text, 1f),
                new("Customer", CellKind.Text, 2.4f), new("Paid by", CellKind.Text, 1f), new("Reference", CellKind.Text, 1.4f),
                new("Status", CellKind.Text, 0.9f), new("Amount (₹)", CellKind.Money, 1.2f)
            ]
        };
        AddListNotes(sheet, query.Search, SearchInLabel(query.SearchIn), query.From, query.To, query.Status == PaymentStatusFilter.All ? null : query.Status.ToString(),
            query.CustomerId);
        if (query.Mode is { } mode)
        {
            sheet.Notes.Add("Paid by: " + ExportText.Mode(mode));
        }
        foreach (var p in rows)
        {
            sheet.Rows.Add([p.ReceiptNumber, p.PaymentDate, p.CustomerCode, p.CustomerName, ExportText.Mode(p.Mode), p.ReferenceNumber,
                p.Status.ToString(), p.Amount]);
        }
        var active = rows.Where(p => p.Status == PaymentStatus.Active).ToList();
        sheet.Summary.Add(("Receipts", rows.Count, CellKind.Integer));
        sheet.Summary.Add(("Total received (active)", active.Sum(p => p.Amount), CellKind.Money));
        sheet.TotalsRow = ["Total (active)", null, null, null, null, null, null, active.Sum(p => p.Amount)];

        return await SheetFileAsync(sheet, format, "receipts", rows.Count, cancellationToken);
    }

    public async Task<ExportFile> QuotationListAsync(QuotationListQuery query, ExportFormat format, CancellationToken cancellationToken)
    {
        var rows = await AllPagesAsync(page => quotations.ListAsync(Paged(query, page), cancellationToken));

        var sheet = new ExportSheet
        {
            Title = "Quotations",
            FileStem = $"quotations-{Today()}",
            Columns =
            [
                new("Quotation", CellKind.Text, 1.2f), new("Date", CellKind.Date, 1f), new("To", CellKind.Text, 2.6f),
                new("Address", CellKind.Text, 2.4f), new("Items", CellKind.Integer, 0.6f), new("Grand total (₹)", CellKind.WholeRupees, 1.2f)
            ]
        };
        AddListNotes(sheet, query.Search, query.SearchIn == QuotationSearchField.All ? null : query.SearchIn.ToString(), query.From, query.To, null, null);
        foreach (var q in rows)
        {
            sheet.Rows.Add([q.QuotationNumber, q.QuotationDate, q.ToName, q.ToAddress?.Split('\n')[0], q.LineCount, q.GrandTotal]);
        }
        sheet.Summary.Add(("Quotations", rows.Count, CellKind.Integer));
        sheet.Summary.Add(("Total quoted", rows.Sum(q => q.GrandTotal), CellKind.WholeRupees));
        sheet.TotalsRow = ["Total", null, null, null, rows.Sum(q => q.LineCount), rows.Sum(q => q.GrandTotal)];

        return await SheetFileAsync(sheet, format, "quotations", rows.Count, cancellationToken);
    }

    // ---------------------------------------------------------------- reports (Admin, audited)

    public async Task<ExportFile> OutstandingReportAsync(OutstandingReportQuery query, ExportFormat format, CancellationToken cancellationToken)
    {
        OutstandingSummary? summary = null;
        var rows = await AllPagesAsync(async page =>
        {
            var result = await reports.GetOutstandingAsync(Paged(query, page), cancellationToken);
            summary ??= result.Summary;
            return result.Customers;
        });

        var sheet = new ExportSheet
        {
            Title = "Outstanding report",
            FileStem = $"outstanding-customers-{Today()}",
            Columns =
            [
                new("Code", CellKind.Text, 0.9f), new("Customer", CellKind.Text, 2.6f), new("Phone", CellKind.Text, 1.2f),
                new("Status", CellKind.Text, 0.9f), new("Amount (₹)", CellKind.Money, 1.2f), new("Last sale", CellKind.Date, 1f),
                new("Last payment", CellKind.Date, 1f), new("Active", CellKind.Text, 0.6f)
            ],
            EmptyText = "No customers match this report."
        };
        sheet.Notes.Add("Showing: " + query.Type switch
        {
            OutstandingType.Advance => "customers who paid in advance",
            OutstandingType.All => "customers who owe us and customers who paid in advance",
            _ => "customers who owe us"
        });
        if (query.MinAmount is { } min && min > 0)
        {
            sheet.Notes.Add("Balance of at least " + Rupees.Format(min));
        }
        if (TextInput.CleanLine(query.Search) is { } search)
        {
            sheet.Notes.Add($"Search: \"{search}\"");
        }
        foreach (var r in rows)
        {
            sheet.Rows.Add([r.Code, r.Name, r.Phone, r.Status.ToString(), r.Amount, r.LastSaleDate, r.LastPaymentDate, r.IsActive]);
        }
        var s = summary ?? new OutstandingSummary(0, 0, 0, 0);
        sheet.Summary.Add(("Customers", s.CustomerCount, CellKind.Integer));
        sheet.Summary.Add(("Total due from customers", s.TotalDue, CellKind.Money));
        sheet.Summary.Add(("Advance held", s.TotalAdvance, CellKind.Money));
        sheet.Summary.Add(("Net (due minus advance)", s.NetBalance, CellKind.Money));

        return await SheetFileAsync(sheet, format, "outstanding-customers", rows.Count, cancellationToken);
    }

    public async Task<ExportFile> SalesReportAsync(SalesReportQuery query, ExportFormat format, CancellationToken cancellationToken)
    {
        var report = await reports.GetSalesAsync(query, cancellationToken);
        var byDay = report.GroupBy == ReportGroupBy.Day;

        var sheet = new ExportSheet
        {
            Title = "Sales report",
            FileStem = $"sales-report-{ExportText.FileDate(report.From)}-to-{ExportText.FileDate(report.To)}",
            Columns =
            [
                new(byDay ? "Day" : "Month", CellKind.Text, 1.2f), new("Invoices", CellKind.Integer, 0.8f), new("Sub-total (₹)", CellKind.Money, 1.2f),
                new("Discount (₹)", CellKind.Money, 1.1f), new("Total (₹)", CellKind.Money, 1.2f)
            ],
            EmptyText = "No sales in this period."
        };
        sheet.Notes.Add($"Invoices dated {ExportText.Date(report.From)} to {ExportText.Date(report.To)}, {(byDay ? "day by day" : "month by month")}.");
        if (query.CustomerId is not null)
        {
            sheet.Notes.Add("One customer only.");
        }
        if (report.Summary.CancelledInvoiceCount > 0)
        {
            sheet.Notes.Add($"Not counted: {report.Summary.CancelledInvoiceCount} cancelled invoice(s) worth {Rupees.Format(report.Summary.CancelledTotal)}.");
        }
        foreach (var r in report.Rows)
        {
            sheet.Rows.Add([PeriodLabel(r.Period, byDay), r.InvoiceCount, r.SubTotal, r.DiscountTotal, r.GrandTotal]);
        }
        sheet.Summary.Add(("Invoices", report.Summary.InvoiceCount, CellKind.Integer));
        sheet.Summary.Add(("Discount given", report.Summary.DiscountTotal, CellKind.Money));
        sheet.Summary.Add(("Total sales", report.Summary.GrandTotal, CellKind.Money));
        sheet.TotalsRow = ["Total", report.Summary.InvoiceCount, report.Summary.SubTotal, report.Summary.DiscountTotal, report.Summary.GrandTotal];

        return await SheetFileAsync(sheet, format, "sales-report", report.Rows.Count, cancellationToken);
    }

    public async Task<ExportFile> ReceiptsReportAsync(ReceiptsReportQuery query, ExportFormat format, CancellationToken cancellationToken)
    {
        var report = await reports.GetReceiptsAsync(query, cancellationToken);
        var byDay = report.GroupBy == ReportGroupBy.Day;

        var sheet = new ExportSheet
        {
            Title = "Receipts report",
            FileStem = $"receipts-report-{ExportText.FileDate(report.From)}-to-{ExportText.FileDate(report.To)}",
            Columns = [new(byDay ? "Day" : "Month", CellKind.Text, 1.2f), new("Payments", CellKind.Integer, 0.8f), new("Amount received (₹)", CellKind.Money, 1.4f)],
            EmptyText = "No payments in this period."
        };
        sheet.Notes.Add($"Payments dated {ExportText.Date(report.From)} to {ExportText.Date(report.To)}, {(byDay ? "day by day" : "month by month")}.");
        if (query.Mode is { } mode)
        {
            sheet.Notes.Add("Paid by: " + ExportText.Mode(mode));
        }
        if (query.CustomerId is not null)
        {
            sheet.Notes.Add("One customer only.");
        }
        if (report.Summary.ReversedPaymentCount > 0)
        {
            sheet.Notes.Add($"Not counted: {report.Summary.ReversedPaymentCount} reversed payment(s) worth {Rupees.Format(report.Summary.ReversedTotal)}.");
        }
        foreach (var r in report.Rows)
        {
            sheet.Rows.Add([PeriodLabel(r.Period, byDay), r.PaymentCount, r.Amount]);
        }
        sheet.Summary.Add(("Payments", report.Summary.PaymentCount, CellKind.Integer));
        sheet.Summary.Add(("Total received", report.Summary.TotalReceived, CellKind.Money));
        sheet.TotalsRow = ["Total", report.Summary.PaymentCount, report.Summary.TotalReceived];

        if (report.Summary.ByMode.Count > 0)
        {
            sheet.Extra = ("By payment mode",
                [new("Paid by", CellKind.Text, 1.2f), new("Payments", CellKind.Integer, 0.8f), new("Amount (₹)", CellKind.Money, 1.4f)],
                report.Summary.ByMode.Select(m => new object?[] { ExportText.Mode(m.Mode), m.PaymentCount, m.Amount }).ToList());
        }

        return await SheetFileAsync(sheet, format, "receipts-report", report.Rows.Count, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<ExportFile> DocumentFileAsync(ExportDocument doc, ExportFormat format, CancellationToken cancellationToken)
    {
        var business = await BusinessAsync(cancellationToken);
        var content = format == ExportFormat.Pdf
            ? PdfWriter.Document(doc, business, GeneratedOn())
            : ExcelWriter.Document(doc, business);
        return File(doc.FileStem, format, content);
    }

    private async Task<ExportFile> SheetFileAsync(ExportSheet sheet, ExportFormat format, string what, int rowCount,
        CancellationToken cancellationToken)
    {
        var business = await BusinessAsync(cancellationToken);
        var content = format == ExportFormat.Pdf
            ? PdfWriter.Sheet(sheet, business, GeneratedOn())
            : ExcelWriter.Sheet(sheet, business);

        var filters = sheet.Notes.Count > 0 ? string.Join(" ", sheet.Notes) : "none";
        await audit.LogAsync("Report.Exported", "Report", what,
            $"{ExportFormats.Extension(format).ToUpperInvariant()} '{what}': {rowCount} row(s). Filters: {filters}",
            cancellationToken: cancellationToken);

        return File(sheet.FileStem, format, content);
    }

    private static ExportFile File(string stem, ExportFormat format, byte[] content) =>
        new($"{ExportText.SafeFileStem(stem)}.{ExportFormats.Extension(format)}", ExportFormats.ContentType(format), content);

    /// <summary>Business details (name, owner, address, GSTIN) and the business's logo, for the letterhead.</summary>
    private async Task<BusinessHeader> BusinessAsync(CancellationToken cancellationToken)
    {
        var b = await businessProfile.GetAsync(cancellationToken);
        byte[]? logo = null;
        var isSvg = false;
        if (tenantContext.TenantId is { } tenantId && await tenants.GetLogoAsync(tenantId, cancellationToken) is { } file)
        {
            logo = file.Data;
            isSvg = file.ContentType.Contains("svg", StringComparison.OrdinalIgnoreCase);
        }

        var owner = string.Join(" | ", new[] { b.OwnerName, b.Phone is { Length: > 0 } phone ? "Mobile: " + phone : null }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        var contact = string.Join(" | ", new[] { b.GstNumber is { Length: > 0 } gst ? "GSTIN: " + gst : null, b.Email }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        return new BusinessHeader(b.BusinessName, Empty(owner), b.Tagline, b.Address, Empty(contact), logo, isSvg);
    }

    /// <summary>Reads every page of a list (in big batches), refusing more than the export limit.</summary>
    private static async Task<List<T>> AllPagesAsync<T>(Func<int, Task<PagedResult<T>>> fetch)
    {
        var first = await fetch(1);
        if (first.TotalCount > ReportRules.MaxExportRows)
        {
            throw new BusinessRuleException(
                $"This export has {first.TotalCount:N0} rows, and the limit is {ReportRules.MaxExportRows:N0}. Choose fewer dates or add a filter.");
        }
        var all = new List<T>(first.Items);
        for (var page = 2; all.Count < first.TotalCount && page <= first.TotalPages; page++)
        {
            all.AddRange((await fetch(page)).Items);
        }
        return all;
    }

    private static SaleListQuery Paged(SaleListQuery q, int page) => new()
    {
        Search = q.Search, SearchIn = q.SearchIn, CustomerId = q.CustomerId, Status = q.Status, From = q.From, To = q.To,
        SortBy = q.SortBy, SortDirection = q.SortDirection, Page = page, PageSize = BatchSize
    };

    private static PaymentListQuery Paged(PaymentListQuery q, int page) => new()
    {
        Search = q.Search, SearchIn = q.SearchIn, CustomerId = q.CustomerId, Status = q.Status, Mode = q.Mode, From = q.From, To = q.To,
        SortBy = q.SortBy, SortDirection = q.SortDirection, Page = page, PageSize = BatchSize
    };

    private static QuotationListQuery Paged(QuotationListQuery q, int page) => new()
    {
        Search = q.Search, SearchIn = q.SearchIn, From = q.From, To = q.To, SortBy = q.SortBy, SortDirection = q.SortDirection, Page = page, PageSize = BatchSize
    };

    private static OutstandingReportQuery Paged(OutstandingReportQuery q, int page) => new()
    {
        Search = q.Search, Type = q.Type, MinAmount = q.MinAmount, SortBy = q.SortBy, SortDirection = q.SortDirection,
        Page = page, PageSize = BatchSize
    };

    /// <summary>"Customer name", "Number" ... for the "Search by" note; null when everything was searched.</summary>
    private static string? SearchInLabel(DocumentSearchField field) => field switch
    {
        DocumentSearchField.Number => "Number",
        DocumentSearchField.CustomerName => "Customer name",
        DocumentSearchField.CustomerCode => "Customer code",
        DocumentSearchField.Phone => "Phone",
        _ => null,
    };

    private static void AddListNotes(ExportSheet sheet, string? search, string? searchIn, DateOnly? from, DateOnly? to, string? status, Guid? customerId)
    {
        if (TextInput.CleanLine(search) is { } text)
        {
            sheet.Notes.Add(searchIn is null ? $"Search: \"{text}\"" : $"Search: \"{text}\" (in {searchIn})");
        }
        if (from is not null || to is not null)
        {
            sheet.Notes.Add($"Dates: {(from is { } f ? ExportText.Date(f) : "the start")} to {(to is { } t ? ExportText.Date(t) : "today")}");
        }
        if (status is not null)
        {
            sheet.Notes.Add("Status: " + status);
        }
        if (customerId is not null)
        {
            sheet.Notes.Add("One customer only.");
        }
    }

    private static string PeriodLabel(DateOnly period, bool byDay) =>
        byDay ? ExportText.Date(period) : period.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The customer's balance when the file is made (not when the payment was recorded), in words, never a minus sign.</summary>
    private string BalanceLine(CustomerBalanceSummary balance)
    {
        var on = ExportText.Date(BusinessDate.Today(clock));
        return balance.Status switch
        {
            BalanceStatus.Due => $"Customer's balance on {on}: {Rupees.Format(balance.Balance)} due.",
            BalanceStatus.Advance => $"Customer's balance on {on}: {Rupees.Format(-balance.Balance)} held as advance.",
            _ => $"Customer's balance on {on}: settled (nothing due)."
        };
    }

    private string Today() => ExportText.FileDate(BusinessDate.Today(clock));

    private string GeneratedOn() => "Generated on " + ExportText.Date(BusinessDate.Today(clock)) + " by Furniture Khata";

    private static IEnumerable<string> Lines(string text) =>
        text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);

    private static string? Empty(string text) => text.Length == 0 ? null : text;
}
