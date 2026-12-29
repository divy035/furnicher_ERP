using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Exports;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Sales;
using Furniture.Application.DTOs.Tenants;
using Furniture.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Exports;

/// <summary>
/// Excel and PDF downloads through the real API: real files (a valid workbook / a PDF), the right numbers,
/// text never turned into a formula, the right people only, the business's own data only, and bulk
/// exports written to the audit log.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ExportApiTests(ApiFactory factory)
{
    private async Task<HttpClient> ClientAsync(string role = Roles.Admin) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static async Task<byte[]> DownloadAsync(HttpClient client, string url, string contentType)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        return await response.Content.ReadAsByteArrayAsync();
    }

    private static XLWorkbook Workbook(byte[] bytes) => new(new MemoryStream(bytes));

    private static IEnumerable<IXLCell> Cells(XLWorkbook workbook) => workbook.Worksheet(1).CellsUsed();

    private static void AssertPdf(byte[] bytes)
    {
        Assert.True(bytes.Length > 1000, "a PDF with content");
        Assert.Equal("%PDF-", System.Text.Encoding.ASCII.GetString(bytes, 0, 5));
    }

    [Fact]
    public async Task Invoice_downloads_as_a_real_workbook_with_the_lines_and_totals_and_as_a_pdf()
    {
        var admin = await ClientAsync();
        var customer = await admin.NewCustomerAsync("Export Customer " + BusinessData.LetterToken());
        var item = await admin.NewItemAsync(price: 12_500m);
        var sale = await admin.NewSaleAsync(customer.Id, item, quantity: 2m, discount: 500m);

        var response = await admin.GetAsync($"/api/v1/sales/{sale.Id}/export.xlsx");
        Assert.Equal($"{sale.InvoiceNumber}.xlsx", response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName);

        var bytes = await DownloadAsync(admin, $"/api/v1/sales/{sale.Id}/export.xlsx", ExportFormats.XlsxContentType);
        using (var book = Workbook(bytes))
        {
            var cells = Cells(book).ToList();
            Assert.Contains(cells, c => c.GetString() == "INVOICE");
            Assert.Contains(cells, c => c.GetString() == sale.InvoiceNumber);
            Assert.Contains(cells, c => c.GetString() == customer.Name);
            // Money is a real number Excel can add up: 2 × 12,500 − 500 = 24,500.
            Assert.Contains(cells, c => c.DataType == XLDataType.Number && c.GetDouble() == 24_500d);
            Assert.Contains(cells, c => c.GetString() == AmountInWords.Rupees(24_500m));
        }

        AssertPdf(await DownloadAsync(admin, $"/api/v1/sales/{sale.Id}/export.pdf", ExportFormats.PdfContentType));
    }

    [Fact]
    public async Task Text_that_looks_like_a_formula_stays_plain_text_in_excel()
    {
        var admin = await ClientAsync();
        var evil = "=HYPERLINK(\"http://evil.example\",\"Click\") " + BusinessData.LetterToken();
        var customer = await admin.NewCustomerAsync(evil);
        var sale = await admin.NewSaleAsync(customer.Id, await admin.NewItemAsync());

        foreach (var url in new[] { $"/api/v1/sales/{sale.Id}/export.xlsx", $"/api/v1/sales/export.xlsx?search={Uri.EscapeDataString(sale.InvoiceNumber)}" })
        {
            using var book = Workbook(await DownloadAsync(admin, url, ExportFormats.XlsxContentType));
            var cell = Assert.Single(Cells(book), c => c.GetString() == evil);
            Assert.False(cell.HasFormula);
            Assert.Equal(XLDataType.Text, cell.DataType);
        }
    }

    [Fact]
    public async Task Receipt_and_quotation_download_in_both_formats()
    {
        var admin = await ClientAsync();
        var customer = await admin.NewCustomerAsync(openingDue: 5000m);
        var payment = await admin.NewPaymentAsync(customer.Id, 3000m, reference: "UPI-12345");
        var quotation = await (await admin.PostAsJsonAsync("/api/v1/quotations",
                new SaveQuotationRequest(null, "EUREKA LAB", "Unjha Branch", null,
                    [new("Working Table", 154m, 30m, 24m, 1, 850m), new("Glass Division", 14.5m, 39m, null, 8, 300m)], null),
                TestJson.Options))
            .ReadAsync<QuotationResponse>();

        using (var book = Workbook(await DownloadAsync(admin, $"/api/v1/payments/{payment.Id}/export.xlsx", ExportFormats.XlsxContentType)))
        {
            var cells = Cells(book).ToList();
            Assert.Contains(cells, c => c.GetString() == "PAYMENT RECEIPT");
            Assert.Contains(cells, c => c.GetString() == "UPI-12345");
            Assert.Contains(cells, c => c.GetString().Contains("₹2,000.00 due"));
        }
        AssertPdf(await DownloadAsync(admin, $"/api/v1/payments/{payment.Id}/export.pdf", ExportFormats.PdfContentType));

        using (var book = Workbook(await DownloadAsync(admin, $"/api/v1/quotations/{quotation.Id}/export.xlsx", ExportFormats.XlsxContentType)))
        {
            var cells = Cells(book).ToList();
            Assert.Contains(cells, c => c.GetString() == "QUOTATION");
            Assert.Contains(cells, c => c.GetString() == "154 × 30 × 24");
            Assert.Contains(cells, c => c.DataType == XLDataType.Number && c.GetDouble() == (double)quotation.GrandTotal);
        }
        AssertPdf(await DownloadAsync(admin, $"/api/v1/quotations/{quotation.Id}/export.pdf", ExportFormats.PdfContentType));
    }

    [Fact]
    public async Task Invoice_list_follows_the_screen_filters_and_is_audited()
    {
        var admin = await ClientAsync();
        var token = BusinessData.LetterToken();
        var customer = await admin.NewCustomerAsync("List Export " + token);
        var item = await admin.NewItemAsync(price: 1000m);
        var first = await admin.NewSaleAsync(customer.Id, item);
        var second = await admin.NewSaleAsync(customer.Id, item, quantity: 3m);
        var cancelled = await admin.NewSaleAsync(customer.Id, item);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/v1/sales/{cancelled.Id}/cancel",
            new CancelSaleRequest("Entered by mistake", null), TestJson.Options)).StatusCode);

        using (var book = Workbook(await DownloadAsync(admin, $"/api/v1/sales/export.xlsx?search={token}", ExportFormats.XlsxContentType)))
        {
            var texts = Cells(book).Select(c => c.GetString()).ToList();
            Assert.Contains(first.InvoiceNumber, texts);
            Assert.Contains(second.InvoiceNumber, texts);
            Assert.Contains(cancelled.InvoiceNumber, texts);
            Assert.Contains("Cancelled", texts);
            Assert.Contains($"Search: \"{token}\"", texts);
        }

        using (var book = Workbook(await DownloadAsync(admin, $"/api/v1/sales/export.xlsx?search={token}&status=Active", ExportFormats.XlsxContentType)))
        {
            var texts = Cells(book).Select(c => c.GetString()).ToList();
            Assert.DoesNotContain(cancelled.InvoiceNumber, texts);
            // Totals row: the active invoices only (1,000 + 3,000).
            Assert.Contains(Cells(book), c => c.DataType == XLDataType.Number && c.GetDouble() == 4000d);
        }

        AssertPdf(await DownloadAsync(admin, $"/api/v1/sales/export.pdf?search={token}", ExportFormats.PdfContentType));

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var details = await db.AuditLogs.IgnoreQueryFilters()
                .Where(a => a.Action == "Report.Exported" && a.EntityId == "invoices" && a.Details!.Contains(token))
                .Select(a => a.Details!).ToListAsync();
            Assert.Contains(details, d => d.StartsWith("XLSX 'invoices': 3 row(s)"));
            Assert.Contains(details, d => d.StartsWith("PDF 'invoices': 3 row(s)"));
        }
    }

    [Theory]
    [InlineData("/api/v1/payments/export.xlsx")]
    [InlineData("/api/v1/quotations/export.pdf")]
    [InlineData("/api/v1/reports/outstanding.xlsx?type=All")]
    [InlineData("/api/v1/reports/outstanding.pdf")]
    [InlineData("/api/v1/reports/sales.xlsx?groupBy=Month")]
    [InlineData("/api/v1/reports/sales.pdf")]
    [InlineData("/api/v1/reports/receipts.xlsx")]
    [InlineData("/api/v1/reports/receipts.pdf?groupBy=Month")]
    public async Task Every_list_and_report_downloads_for_an_admin(string url)
    {
        var admin = await ClientAsync();
        var customer = await admin.NewCustomerAsync();
        await admin.NewSaleAsync(customer.Id, await admin.NewItemAsync());
        await admin.NewPaymentAsync(customer.Id, 100m);

        var pdf = url.Contains(".pdf");
        var bytes = await DownloadAsync(admin, url, pdf ? ExportFormats.PdfContentType : ExportFormats.XlsxContentType);
        if (pdf)
        {
            AssertPdf(bytes);
        }
        else
        {
            using var book = Workbook(bytes);
            Assert.NotEmpty(Cells(book));
        }
    }

    [Fact]
    public async Task Staff_can_download_one_document_but_not_whole_lists_or_reports()
    {
        var admin = await ClientAsync();
        var customer = await admin.NewCustomerAsync();
        var sale = await admin.NewSaleAsync(customer.Id, await admin.NewItemAsync());

        var staff = await ClientAsync(Roles.Staff);
        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"/api/v1/sales/{sale.Id}/export.pdf")).StatusCode);
        foreach (var url in new[]
                 {
                     "/api/v1/sales/export.xlsx", "/api/v1/payments/export.pdf", "/api/v1/quotations/export.xlsx",
                     "/api/v1/reports/outstanding.pdf", "/api/v1/reports/sales.xlsx", "/api/v1/reports/receipts.pdf"
                 })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync(url)).StatusCode);
        }
    }

    [Fact]
    public async Task Needs_a_login_and_the_platform_owner_gets_nothing()
    {
        var admin = await ClientAsync();
        var sale = await admin.NewSaleAsync((await admin.NewCustomerAsync()).Id, await admin.NewItemAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync($"/api/v1/sales/{sale.Id}/export.pdf")).StatusCode);
        var superAdmin = await factory.CreateAuthorizedClientAsync(await factory.GetSuperAdminAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await superAdmin.GetAsync($"/api/v1/sales/{sale.Id}/export.pdf")).StatusCode);
    }

    [Fact]
    public async Task Another_business_cannot_download_my_invoice()
    {
        var mine = await ClientAsync();
        var sale = await mine.NewSaleAsync((await mine.NewCustomerAsync()).Id, await mine.NewItemAsync());

        var superAdmin = await factory.CreateAuthorizedClientAsync(await factory.GetSuperAdminAsync());
        var code = "biz-" + Guid.NewGuid().ToString("N")[..10];
        Assert.Equal(HttpStatusCode.Created, (await superAdmin.PostAsJsonAsync("/api/v1/tenants",
            new CreateTenantRequest(code, "Business " + code, "owner", "Owner", AuthTestHelpers.DefaultPassword))).StatusCode);
        var other = await factory.CreateAuthorizedClientAsync(
            new TestUser(Guid.Empty, "owner", AuthTestHelpers.DefaultPassword, Roles.Admin, code));

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/sales/{sale.Id}/export.xlsx")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/sales/{sale.Id}/export.pdf")).StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/sales/export.csv")]
    [InlineData("/api/v1/sales/export.docx")]
    [InlineData("/api/v1/reports/outstanding.exe")]
    public async Task Only_xlsx_and_pdf_exist(string url)
    {
        Assert.Equal(HttpStatusCode.NotFound, (await (await ClientAsync()).GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Bad_list_filters_are_refused()
    {
        var admin = await ClientAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/v1/sales/export.xlsx?from=2026-12-10&to=2026-12-01")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"/api/v1/quotations/export.pdf?search={new string('x', 101)}")).StatusCode);
    }

    [Fact]
    public void Amount_in_words_matches_the_printed_quotation()
    {
        Assert.Equal("Rupees Two Lakh Thirty Five Thousand Five Hundred Twenty Seven Only", AmountInWords.Rupees(235_527m));
        Assert.Equal("Rupees Ten and Fifty Paise Only", AmountInWords.Rupees(10.50m));
        Assert.Equal("Rupees Zero Only", AmountInWords.Rupees(0m));
        Assert.Equal("Rupees One Crore Two Lakh Three Thousand Four Only", AmountInWords.Rupees(1_02_03_004m));
    }
}
