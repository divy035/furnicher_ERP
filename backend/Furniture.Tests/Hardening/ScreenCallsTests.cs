using System.Net;
using Furniture.Application.Common;
using Furniture.Tests.Infrastructure;

namespace Furniture.Tests.Hardening;

/// <summary>
/// The screens send their requests with fixed query strings. This test sends EXACTLY those addresses to the real
/// API (real database, real validation, real permissions), for Staff and for Admin, so a renamed parameter, a
/// wrong enum value or a missing permission shows up here instead of as an error on the screen.
/// Keep the list in step with the frontend (Dashboard and "New invoice / New receipt: choose the customer").
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ScreenCallsTests(ApiFactory factory)
{
    private static readonly string Today = DateTime.UtcNow.AddHours(5.5).ToString("yyyy-MM-dd");

    /// <summary>src/pages/dashboard/DashboardPage.tsx</summary>
    private static readonly string[] DashboardCalls =
    [
        $"/api/v1/reports/sales?from={Today}&to={Today}",
        "/api/v1/reports/sales?groupBy=Month",
        $"/api/v1/reports/receipts?from={Today}&to={Today}",
        "/api/v1/reports/outstanding?type=Due&sortBy=Balance&sortDirection=Desc&page=1&pageSize=5",
        "/api/v1/items?status=Active&stock=OutOfStock&page=1&pageSize=5",
        "/api/v1/sales?sortBy=InvoiceDate&sortDirection=Desc&page=1&pageSize=5",
        "/api/v1/quotations?sortBy=QuotationDate&sortDirection=Desc&page=1&pageSize=5",
        // The links on the Dashboard tiles open these list addresses.
        $"/api/v1/sales?from={Today}&to={Today}&status=All&sortBy=InvoiceDate&sortDirection=Desc&page=1&pageSize=20",
        $"/api/v1/payments?from={Today}&to={Today}&status=All&sortBy=PaymentDate&sortDirection=Desc&page=1&pageSize=20",
    ];

    /// <summary>src/pages/customers/ChooseCustomerPage.tsx (no search, and with a search)</summary>
    private static readonly string[] ChooseCustomerCalls =
    [
        "/api/v1/customers?status=Active&sortBy=CreatedAt&sortDirection=Desc&page=1&pageSize=10",
        "/api/v1/customers?search=ram&status=Active&sortBy=Name&sortDirection=Asc&page=1&pageSize=10",
    ];

    /// <summary>src/pages/quotations/QuotationInvoicePage.tsx (customer search by the party's phone, and the work items)</summary>
    private static readonly string[] QuotationInvoiceCalls =
    [
        "/api/v1/customers?search=9876543210&status=Active&sortBy=Name&sortDirection=Asc&page=1&pageSize=5",
        "/api/v1/customers?search=EUREKA+LAB&status=Active&sortBy=Name&sortDirection=Asc&page=1&pageSize=5",
        "/api/v1/items?status=Active&stock=NotTracked&sortBy=Name&sortDirection=Asc&page=1&pageSize=100",
    ];

    public static TheoryData<string> Roles_ => new() { Roles.Staff, Roles.Admin };

    [Theory]
    [MemberData(nameof(Roles_))]
    public async Task Every_address_the_dashboard_and_the_customer_chooser_use_answers_200(string role)
    {
        var client = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));
        // Some data, so the lists and totals are not all empty.
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));
        var customer = await admin.NewCustomerAsync("Screen Calls " + BusinessData.LetterToken());
        await admin.NewSaleAsync(customer.Id, await admin.NewItemAsync(price: 1500m));

        var failures = new List<string>();
        foreach (var url in DashboardCalls.Concat(ChooseCustomerCalls).Concat(QuotationInvoiceCalls))
        {
            var response = await client.GetAsync(url);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                failures.Add($"{role}: GET {url} → {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
