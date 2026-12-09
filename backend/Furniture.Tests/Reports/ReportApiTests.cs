using System.Net;
using System.Net.Http.Json;
using System.Text;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Reports;
using Furniture.Domain.Enums;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using static Furniture.Tests.Infrastructure.BusinessData;

namespace Furniture.Tests.Reports;

/// <summary>
/// Phase 8 acceptance checks for the reports: every figure matches the ledger, CSV downloads are
/// Admin-only and safe to open in Excel, and unauthorised callers are refused.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReportApiTests(ApiFactory factory)
{
    private const string Reports = "/api/v1/reports";

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static async Task<IReadOnlyList<string>> ErrorKeysAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys.ToList();
    }

    private static async Task<(string[] Lines, byte[] Bytes)> CsvAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        var text = new UTF8Encoding(false).GetString(bytes)[1..]; // skip the BOM
        return (text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries), bytes);
    }

    // ---------------------------------------------------------------- outstanding report

    private sealed record Scenario(string Token, CustomerResponse Due, CustomerResponse Advance, CustomerResponse Settled);

    /// <summary>Three customers with a shared name token: one owes ₹1,200, one has ₹500 advance, one is settled.</summary>
    private async Task<Scenario> OutstandingScenarioAsync(HttpClient admin)
    {
        var token = LetterToken();
        var item = await admin.NewItemAsync(price: 500m);

        var due = await admin.NewCustomerAsync($"Rpt {token} Alpha", openingDue: 1000m);
        await admin.NewSaleAsync(due.Id, item);                    // +500
        await admin.NewPaymentAsync(due.Id, 300m);                 // −300  → 1,200 due

        var advance = await admin.NewCustomerAsync($"Rpt {token} Bravo");
        await admin.NewPaymentAsync(advance.Id, 500m, PaymentMode.Upi);  // → 500 advance

        var settled = await admin.NewCustomerAsync($"Rpt {token} Charlie");
        await admin.NewSaleAsync(settled.Id, item);                // +500
        await admin.NewPaymentAsync(settled.Id, 500m);             // −500 → settled

        return new Scenario(token, due, advance, settled);
    }

    private static Task<OutstandingReportResponse> OutstandingAsync(HttpClient client, string query) =>
        client.GetFromJsonAsync<OutstandingReportResponse>($"{Reports}/outstanding{query}", TestJson.Options)!;

    [Fact]
    public async Task Outstanding_report_lists_customers_who_owe_by_default()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await OutstandingScenarioAsync(admin);

        var report = await OutstandingAsync(admin, $"?search={s.Token}");

        var row = Assert.Single(report.Customers.Items);
        Assert.Equal(s.Due.Id, row.CustomerId);
        Assert.Equal(1200m, row.Balance);
        Assert.Equal(1200m, row.Amount);
        Assert.Equal(BalanceStatus.Due, row.Status);
        Assert.Equal(Today, row.LastSaleDate);
        Assert.Equal(Today, row.LastPaymentDate);
        Assert.Equal(new OutstandingSummary(1, 1200m, 0m, 1200m), report.Summary);
    }

    [Fact]
    public async Task Outstanding_report_can_show_advances_and_everyone()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await OutstandingScenarioAsync(admin);

        var advance = await OutstandingAsync(admin, $"?search={s.Token}&type=Advance");
        var row = Assert.Single(advance.Customers.Items);
        Assert.Equal(s.Advance.Id, row.CustomerId);
        Assert.Equal(-500m, row.Balance);
        Assert.Equal(500m, row.Amount); // the amount has no sign; the status says it is an advance
        Assert.Equal(BalanceStatus.Advance, row.Status);
        Assert.Null(row.LastSaleDate);
        Assert.Equal(new OutstandingSummary(1, 0m, 500m, -500m), advance.Summary);

        var all = await OutstandingAsync(admin, $"?search={s.Token}&type=All&sortBy=Name&sortDirection=Asc");
        Assert.Equal([s.Due.Id, s.Advance.Id, s.Settled.Id], all.Customers.Items.Select(r => r.CustomerId));
        Assert.Equal(BalanceStatus.Settled, all.Customers.Items[2].Status);
        Assert.Equal(new OutstandingSummary(3, 1200m, 500m, 700m), all.Summary);
    }

    [Fact]
    public async Task Outstanding_report_filters_sorts_and_pages_and_the_summary_covers_every_page()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await OutstandingScenarioAsync(admin);

        var big = await OutstandingAsync(admin, $"?search={s.Token}&type=All&minAmount=1000");
        Assert.Equal([s.Due.Id], big.Customers.Items.Select(r => r.CustomerId)); // |500| and 0 are below ₹1,000

        var byBalance = await OutstandingAsync(admin, $"?search={s.Token}&type=All");
        Assert.Equal([s.Due.Id, s.Settled.Id, s.Advance.Id], byBalance.Customers.Items.Select(r => r.CustomerId)); // 1200, 0, -500

        var page1 = await OutstandingAsync(admin, $"?search={s.Token}&type=All&page=1&pageSize=1");
        Assert.Single(page1.Customers.Items);
        Assert.Equal(3, page1.Customers.TotalCount);
        Assert.Equal(3, page1.Customers.TotalPages);
        Assert.Equal(700m, page1.Summary.NetBalance); // the summary is not limited to the page
    }

    [Fact]
    public async Task Outstanding_report_agrees_with_the_customer_list_and_the_whole_ledger()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await OutstandingScenarioAsync(admin);

        // Same customer, two different screens, same number.
        var listed = await admin.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{s.Due.Id}", TestJson.Options);
        var report = await OutstandingAsync(admin, $"?search={s.Token}");
        Assert.Equal(listed!.Balance.Balance, report.Customers.Items.Single().Balance);

        // Every customer together equals the sum of every ledger entry.
        var everyone = await OutstandingAsync(admin, "?type=All&pageSize=1");
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var ledgerTotal = await db.LedgerEntries.SumAsync(e => e.Debit - e.Credit);
            Assert.Equal(ledgerTotal, everyone.Summary.NetBalance);
            var perCustomer = await db.LedgerEntries.GroupBy(e => e.CustomerId)
                .Select(g => g.Sum(e => e.Debit - e.Credit)).ToListAsync();
            Assert.Equal(perCustomer.Where(b => b > 0).Sum(), everyone.Summary.TotalDue);
            Assert.Equal(-perCustomer.Where(b => b < 0).Sum(), everyone.Summary.TotalAdvance);
        }
    }

    [Theory]
    [InlineData("?type=Bogus")]
    [InlineData("?sortBy=Bogus")]
    [InlineData("?minAmount=-1")]
    [InlineData("?minAmount=99999999999")]
    [InlineData("?pageSize=500")]
    [InlineData("?pageSize=0")]
    [InlineData("?page=0")]
    public async Task Outstanding_report_rejects_invalid_parameters(string queryString)
    {
        var staff = await ClientAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync($"{Reports}/outstanding{queryString}")).StatusCode);
    }

    // ---------------------------------------------------------------- sales report

    private sealed record SalesScenario(CustomerResponse Customer, DateOnly D1, DateOnly D2);

    /// <summary>One customer: ₹1,000 (40 days ago), ₹1,900 (10 days ago, ₹100 discount), ₹4,000 today in two invoices, and one ₹1,000 invoice that is cancelled.</summary>
    private async Task<SalesScenario> SalesScenarioAsync(HttpClient admin)
    {
        var customer = await admin.NewCustomerAsync();
        var item = await admin.NewItemAsync(price: 1000m);
        var d1 = Today.AddDays(-40);
        var d2 = Today.AddDays(-10);

        await admin.NewSaleAsync(customer.Id, item, 1m, d1);
        await admin.NewSaleAsync(customer.Id, item, 2m, d2, discount: 100m);
        await admin.NewSaleAsync(customer.Id, item, 3m);
        await admin.NewSaleAsync(customer.Id, item, 1m);
        var cancelled = await admin.NewSaleAsync(customer.Id, item, 1m, Today.AddDays(-5));
        var cancel = await admin.PostAsJsonAsync($"/api/v1/sales/{cancelled.Id}/cancel",
            new Furniture.Application.DTOs.Sales.CancelSaleRequest("Customer changed their mind", null), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        return new SalesScenario(customer, d1, d2);
    }

    private static Task<SalesReportResponse> SalesAsync(HttpClient client, string query) =>
        client.GetFromJsonAsync<SalesReportResponse>($"{Reports}/sales{query}", TestJson.Options)!;

    [Fact]
    public async Task Sales_report_totals_active_invoices_per_day_and_shows_cancelled_ones_separately()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await SalesScenarioAsync(admin);

        var report = await SalesAsync(admin, $"?customerId={s.Customer.Id}&from={Today.AddDays(-60):yyyy-MM-dd}&to={Today:yyyy-MM-dd}");

        Assert.Equal(Today.AddDays(-60), report.From);
        Assert.Equal(Today, report.To);
        Assert.Equal(ReportGroupBy.Day, report.GroupBy);
        Assert.Equal([s.D1, s.D2, Today], report.Rows.Select(r => r.Period));
        Assert.Equal([s.D1.ToString("yyyy-MM-dd"), s.D2.ToString("yyyy-MM-dd"), Today.ToString("yyyy-MM-dd")], report.Rows.Select(r => r.Label));
        Assert.Equal([1, 1, 2], report.Rows.Select(r => r.InvoiceCount));
        Assert.Equal([1000m, 1900m, 4000m], report.Rows.Select(r => r.GrandTotal));
        Assert.Equal([0m, 100m, 0m], report.Rows.Select(r => r.DiscountTotal));
        Assert.Equal([1000m, 2000m, 4000m], report.Rows.Select(r => r.SubTotal));
        Assert.Equal(new SalesReportSummary(4, 7000m, 100m, 6900m, 1, 1000m), report.Summary);
    }

    [Fact]
    public async Task Sales_report_totals_match_the_ledger()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await SalesScenarioAsync(admin);

        var report = await SalesAsync(admin, $"?customerId={s.Customer.Id}&from={Today.AddDays(-60):yyyy-MM-dd}&to={Today:yyyy-MM-dd}");

        // Charges posted to the khata, minus the charges taken back when an invoice was cancelled.
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var charged = await db.LedgerEntries.Where(e => e.CustomerId == s.Customer.Id && e.EntryType == LedgerEntryType.Sale)
                .SumAsync(e => e.Debit);
            var takenBack = await db.LedgerEntries.Where(e => e.CustomerId == s.Customer.Id && e.EntryType == LedgerEntryType.SaleCancellation)
                .SumAsync(e => e.Credit);
            Assert.Equal(charged - takenBack, report.Summary.GrandTotal);
            Assert.Equal(report.Summary.GrandTotal, await db.Sales
                .Where(x => x.CustomerId == s.Customer.Id && x.Status == SaleStatus.Active).SumAsync(x => x.GrandTotal));
        }
        // And the customer's balance is exactly what the report says was sold (no payments yet).
        var customer = await admin.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{s.Customer.Id}", TestJson.Options);
        Assert.Equal(report.Summary.GrandTotal, customer!.Balance.Balance);
    }

    [Fact]
    public async Task Sales_report_can_group_by_month_and_use_a_narrow_range()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await SalesScenarioAsync(admin);
        var wide = $"?customerId={s.Customer.Id}&from={Today.AddDays(-60):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";

        var byMonth = await SalesAsync(admin, wide + "&groupBy=Month");
        var expected = new (DateOnly Day, decimal Total)[] { (s.D1, 1000m), (s.D2, 1900m), (Today, 4000m) }
            .GroupBy(x => new DateOnly(x.Day.Year, x.Day.Month, 1))
            .OrderBy(g => g.Key)
            .Select(g => (Period: g.Key, Total: g.Sum(x => x.Total)))
            .ToList();
        Assert.Equal(expected.Select(e => e.Period), byMonth.Rows.Select(r => r.Period));
        Assert.Equal(expected.Select(e => e.Total), byMonth.Rows.Select(r => r.GrandTotal));
        Assert.All(byMonth.Rows, r => Assert.Matches(@"^\d{4}-\d{2}$", r.Label));
        Assert.Equal(6900m, byMonth.Summary.GrandTotal);

        var narrow = await SalesAsync(admin,
            $"?customerId={s.Customer.Id}&from={Today.AddDays(-12):yyyy-MM-dd}&to={Today.AddDays(-8):yyyy-MM-dd}");
        Assert.Equal(s.D2, Assert.Single(narrow.Rows).Period);
        Assert.Equal(1900m, narrow.Summary.GrandTotal);

        var empty = await SalesAsync(admin, $"?customerId={s.Customer.Id}&from=2020-01-01&to=2020-01-31");
        Assert.Empty(empty.Rows);
        Assert.Equal(new SalesReportSummary(0, 0m, 0m, 0m, 0, 0m), empty.Summary);
    }

    [Fact]
    public async Task Sales_report_defaults_to_this_month_until_today()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await SalesScenarioAsync(admin);

        var report = await SalesAsync(admin, $"?customerId={s.Customer.Id}");

        Assert.Equal(new DateOnly(Today.Year, Today.Month, 1), report.From);
        Assert.Equal(Today, report.To);
        Assert.Equal(4000m, report.Rows.Single(r => r.Period == Today).GrandTotal);
    }

    [Theory]
    [InlineData("?from=2026-12-31&to=2026-01-01")]
    [InlineData("?from=1999-12-31")]
    [InlineData("?from=2000-01-01&to=2026-01-01")]   // longer than 3,660 days
    [InlineData("?groupBy=Year")]
    [InlineData("?customerId=not-a-guid")]
    [InlineData("?from=not-a-date")]
    public async Task Sales_report_rejects_invalid_parameters(string queryString)
    {
        var staff = await ClientAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync($"{Reports}/sales{queryString}")).StatusCode);
    }

    // ---------------------------------------------------------------- receipts report

    private static Task<ReceiptsReportResponse> ReceiptsAsync(HttpClient client, string query) =>
        client.GetFromJsonAsync<ReceiptsReportResponse>($"{Reports}/receipts{query}", TestJson.Options)!;

    private async Task<(CustomerResponse Customer, string Range)> ReceiptsScenarioAsync(HttpClient admin)
    {
        var customer = await admin.NewCustomerAsync(openingDue: 100_000m);
        await admin.NewPaymentAsync(customer.Id, 1000m, PaymentMode.Cash, Today.AddDays(-30));
        await admin.NewPaymentAsync(customer.Id, 2000m, PaymentMode.Upi, Today.AddDays(-10));
        await admin.NewPaymentAsync(customer.Id, 500m, PaymentMode.Upi);
        await admin.NewPaymentAsync(customer.Id, 300m, PaymentMode.BankTransfer);
        var reversed = await admin.NewPaymentAsync(customer.Id, 400m, PaymentMode.Cash);
        var reverse = await admin.PostAsJsonAsync($"/api/v1/payments/{reversed.Id}/reverse",
            new Furniture.Application.DTOs.Payments.ReversePaymentRequest("Entered by mistake", null), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, reverse.StatusCode);
        return (customer, $"?customerId={customer.Id}&from={Today.AddDays(-60):yyyy-MM-dd}&to={Today:yyyy-MM-dd}");
    }

    [Fact]
    public async Task Receipts_report_totals_active_payments_by_day_and_mode_and_shows_reversed_ones_separately()
    {
        var admin = await ClientAsync(Roles.Admin);
        var (_, range) = await ReceiptsScenarioAsync(admin);

        var report = await ReceiptsAsync(admin, range);

        Assert.Equal([Today.AddDays(-30), Today.AddDays(-10), Today], report.Rows.Select(r => r.Period));
        Assert.Equal([1000m, 2000m, 800m], report.Rows.Select(r => r.Amount));
        Assert.Equal([1, 1, 2], report.Rows.Select(r => r.PaymentCount));
        Assert.Equal(4, report.Summary.PaymentCount);
        Assert.Equal(3800m, report.Summary.TotalReceived);
        Assert.Equal(1, report.Summary.ReversedPaymentCount);
        Assert.Equal(400m, report.Summary.ReversedTotal);
        Assert.Equal(
            [new PaymentModeTotal(PaymentMode.Upi, 2, 2500m), new PaymentModeTotal(PaymentMode.Cash, 1, 1000m),
             new PaymentModeTotal(PaymentMode.BankTransfer, 1, 300m)],
            report.Summary.ByMode);
    }

    [Fact]
    public async Task Receipts_report_totals_match_the_ledger_and_can_filter_by_mode()
    {
        var admin = await ClientAsync(Roles.Admin);
        var (customer, range) = await ReceiptsScenarioAsync(admin);

        var report = await ReceiptsAsync(admin, range);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var received = await db.LedgerEntries.Where(e => e.CustomerId == customer.Id && e.EntryType == LedgerEntryType.Payment)
                .SumAsync(e => e.Credit);
            var reversedBack = await db.LedgerEntries.Where(e => e.CustomerId == customer.Id && e.EntryType == LedgerEntryType.PaymentReversal)
                .SumAsync(e => e.Debit);
            Assert.Equal(received - reversedBack, report.Summary.TotalReceived);
        }
        var current = await admin.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{customer.Id}", TestJson.Options);
        Assert.Equal(100_000m - report.Summary.TotalReceived, current!.Balance.Balance);

        var upi = await ReceiptsAsync(admin, range + "&mode=Upi");
        Assert.Equal(2500m, upi.Summary.TotalReceived);
        Assert.Equal(0, upi.Summary.ReversedPaymentCount); // the reversed payment was cash

        var byMonth = await ReceiptsAsync(admin, range + "&groupBy=Month");
        Assert.Equal(3800m, byMonth.Rows.Sum(r => r.Amount));
    }

    [Theory]
    [InlineData("?from=2026-12-31&to=2026-01-01")]
    [InlineData("?mode=Bitcoin")]
    [InlineData("?groupBy=Year")]
    [InlineData("?customerId=not-a-guid")]
    public async Task Receipts_report_rejects_invalid_parameters(string queryString)
    {
        var staff = await ClientAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync($"{Reports}/receipts{queryString}")).StatusCode);
    }

    // ---------------------------------------------------------------- who can see what

    [Theory]
    [InlineData("outstanding")]
    [InlineData("sales")]
    [InlineData("receipts")]
    public async Task Staff_and_admin_can_view_reports_but_anonymous_users_cannot(string report)
    {
        var staff = await ClientAsync(Roles.Staff);
        var admin = await ClientAsync(Roles.Admin);

        Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"{Reports}/{report}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Reports}/{report}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBrowserClient().GetAsync($"{Reports}/{report}")).StatusCode);
    }

    [Theory]
    [InlineData("outstanding.csv")]
    [InlineData("sales.csv")]
    [InlineData("receipts.csv")]
    public async Task Only_an_admin_can_download_csv_files(string file)
    {
        var staff = await ClientAsync(Roles.Staff);
        var admin = await ClientAsync(Roles.Admin);

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.GetAsync($"{Reports}/{file}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBrowserClient().GetAsync($"{Reports}/{file}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Reports}/{file}")).StatusCode);
    }

    // ---------------------------------------------------------------- CSV downloads

    [Fact]
    public async Task Sales_csv_lists_every_invoice_including_cancelled_ones_and_matches_the_report()
    {
        var admin = await ClientAsync(Roles.Admin);
        var s = await SalesScenarioAsync(admin);
        var range = $"?customerId={s.Customer.Id}&from={Today.AddDays(-60):yyyy-MM-dd}&to={Today:yyyy-MM-dd}";

        var response = await admin.GetAsync($"{Reports}/sales.csv{range}");
        var (lines, bytes) = await CsvAsync(response);

        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("utf-8", response.Content.Headers.ContentType.CharSet);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal($"sales-{Today.AddDays(-60):yyyy-MM-dd}-to-{Today:yyyy-MM-dd}.csv", response.Content.Headers.ContentDisposition.FileName);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());

        Assert.StartsWith("Invoice number,Invoice date,Customer code,Customer name,Status,Lines,Sub total,Discount,Tax,Grand total", lines[0]);
        Assert.Equal(6, lines.Length); // header + 5 invoices (one cancelled)
        Assert.Equal(1, lines.Count(l => l.Contains(",Cancelled,")));
        Assert.Contains("Customer changed their mind", lines.Single(l => l.Contains(",Cancelled,")));
        // The Active rows add up to the report's total.
        var activeTotal = lines.Skip(1).Where(l => l.Contains(",Active,")).Sum(l => decimal.Parse(l.Split(',')[9], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(6900m, activeTotal);
    }

    [Fact]
    public async Task Receipts_csv_lists_every_payment_and_neutralises_formulas_in_text()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await admin.NewCustomerAsync(openingDue: 5000m);
        await admin.NewPaymentAsync(customer.Id, 700m, PaymentMode.Upi, reference: "=1+1");
        var gone = await admin.NewPaymentAsync(customer.Id, 100m, PaymentMode.Cash);
        await admin.PostAsJsonAsync($"/api/v1/payments/{gone.Id}/reverse",
            new Furniture.Application.DTOs.Payments.ReversePaymentRequest("Entered twice by mistake", null), TestJson.Options);

        var (lines, _) = await CsvAsync(await admin.GetAsync(
            $"{Reports}/receipts.csv?customerId={customer.Id}&from={Today.AddDays(-5):yyyy-MM-dd}&to={Today:yyyy-MM-dd}"));

        Assert.Equal("Receipt number,Payment date,Customer code,Customer name,Mode,Reference,Amount,Status,Reversal reason", lines[0]);
        Assert.Equal(3, lines.Length);
        var upi = lines.Single(l => l.Contains(",Upi,"));
        Assert.Contains(",'=1+1,700.00,Active,", upi); // "=1+1" can never run as a formula in Excel
        Assert.Contains(",Cash,,100.00,Reversed,Entered twice by mistake", lines.Single(l => l.Contains(",Cash,")));
    }

    [Fact]
    public async Task Outstanding_csv_neutralises_formulas_and_quotes_commas_in_customer_names()
    {
        var admin = await ClientAsync(Roles.Admin);
        var token = LetterToken();
        var customer = await admin.NewCustomerAsync($"=SUM(1+1) {token}, Ahmedabad", openingDue: 250m);

        var (lines, _) = await CsvAsync(await admin.GetAsync($"{Reports}/outstanding.csv?search={token}"));

        Assert.StartsWith("Customer code,Name,Phone,Active,Status,Amount,Balance (due +, advance -)", lines[0].Replace("\"", ""));
        var row = Assert.Single(lines.Skip(1));
        Assert.StartsWith($"{customer.Code},\"'=SUM(1+1) {token}, Ahmedabad\",{customer.Phone},Yes,Due,250.00,250.00,", row);
    }

    [Fact]
    public async Task Every_csv_download_is_written_to_the_audit_log()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await admin.NewCustomerAsync(openingDue: 100m);

        await admin.GetAsync($"{Reports}/sales.csv?customerId={customer.Id}");
        await admin.GetAsync($"{Reports}/receipts.csv?customerId={customer.Id}&mode=Cash");

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var logs = await db.AuditLogs.Where(a => a.Action == "Report.Exported" && a.Details!.Contains(customer.Id.ToString())).ToListAsync();
            Assert.Equal(2, logs.Count);
            Assert.All(logs, l => Assert.NotNull(l.UserId));
            Assert.Contains(logs, l => l.EntityId == "sales");
            Assert.Contains(logs, l => l.EntityId == "receipts" && l.Details!.Contains("mode Cash"));
        }
    }

    [Theory]
    [InlineData("sales.csv?from=2026-12-31&to=2026-01-01")]
    [InlineData("receipts.csv?mode=Bitcoin")]
    [InlineData("outstanding.csv?type=Bogus")]
    public async Task Csv_downloads_reject_invalid_parameters(string path)
    {
        var admin = await ClientAsync(Roles.Admin);

        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync($"{Reports}/{path}")).StatusCode);
    }

    // ---------------------------------------------------------------- the whole business flow

    [Fact]
    public async Task Customer_to_sale_to_payment_to_reports_all_agree()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await admin.NewCustomerAsync(openingDue: 2000m);
        var item = await admin.NewItemAsync(price: 7500m, stock: 10m);

        await admin.NewSaleAsync(customer.Id, item, 2m, discount: 500m);                 // 15,000 − 500 = 14,500
        await admin.NewPaymentAsync(customer.Id, 6000m, PaymentMode.BankTransfer);       // part payment
        await admin.NewPaymentAsync(customer.Id, 1500m, PaymentMode.Cash);

        var range = $"?customerId={customer.Id}&from={Today:yyyy-MM-dd}&to={Today:yyyy-MM-dd}";
        var sales = await SalesAsync(admin, range);
        var receipts = await ReceiptsAsync(admin, range);
        var owed = await OutstandingAsync(admin, $"?search={Uri.EscapeDataString(customer.Name)}");
        var khata = await admin.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{customer.Id}", TestJson.Options);

        Assert.Equal(14_500m, sales.Summary.GrandTotal);
        Assert.Equal(7_500m, receipts.Summary.TotalReceived);
        // opening 2,000 + sales 14,500 − receipts 7,500 = 9,000 due, on every screen.
        Assert.Equal(9_000m, khata!.Balance.Balance);
        Assert.Equal(9_000m, owed.Customers.Items.Single().Balance);
        Assert.Equal(2_000m + sales.Summary.GrandTotal - receipts.Summary.TotalReceived, khata.Balance.Balance);
        Assert.Equal(8m, (await admin.GetFromJsonAsync<Furniture.Application.DTOs.Items.ItemResponse>($"/api/v1/items/{item.Id}", TestJson.Options))!.CurrentStock);
    }
}
