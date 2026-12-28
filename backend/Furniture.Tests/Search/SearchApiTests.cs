using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Search;
using Furniture.Application.DTOs.Tenants;
using Furniture.Domain.Enums;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Tests.Search;

/// <summary>
/// The header search (GET /api/v1/search?q=): one text finds customers, items, invoices, receipts and
/// quotations — only of the logged-in business, never cost prices, at most 5 of each kind.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SearchApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/search";

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static async Task<SearchResponse> SearchAsync(HttpClient client, string q)
    {
        var response = await client.GetAsync($"{Url}?q={Uri.EscapeDataString(q)}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadAsync<SearchResponse>();
    }

    private static SaveQuotationRequest Quotation(string toName) =>
        new(null, toName, "Unjha Branch", null, [new("Working Table", 154m, 30m, 24m, 1, 850m)], null);

    [Fact]
    public async Task One_text_finds_the_customer_their_invoice_and_receipt_the_item_and_the_quotation()
    {
        var admin = await ClientAsync(Roles.Admin);
        var token = BusinessData.LetterToken();
        var customer = await admin.NewCustomerAsync("Search Sharma " + token);
        var item = await admin.NewItemAsync(price: 2500m);
        var sale = await admin.NewSaleAsync(customer.Id, item);
        var payment = await admin.NewPaymentAsync(customer.Id, 1000m);
        var quotation = await (await admin.PostAsJsonAsync("/api/v1/quotations", Quotation("Party " + token), TestJson.Options))
            .ReadAsync<QuotationResponse>();

        var staff = await ClientAsync();
        var byName = await SearchAsync(staff, token);
        Assert.Equal(token, byName.Q);
        Assert.Equal(customer.Id, Assert.Single(byName.Customers).Id);
        var invoice = Assert.Single(byName.Invoices);
        Assert.Equal((sale.Id, sale.InvoiceNumber, SaleStatus.Active), (invoice.Id, invoice.InvoiceNumber, invoice.Status));
        var receipt = Assert.Single(byName.Receipts);
        Assert.Equal((payment.Id, 1000m), (receipt.Id, receipt.Amount));
        Assert.Equal(quotation.Id, Assert.Single(byName.Quotations).Id);

        // Item by its code; invoice, receipt and quotation by their numbers.
        var byCode = await SearchAsync(staff, item.Code);
        var itemHit = Assert.Single(byCode.Items);
        Assert.Equal((item.Id, 2500m), (itemHit.Id, itemHit.SellingPrice));
        Assert.Contains((await SearchAsync(staff, sale.InvoiceNumber)).Invoices, i => i.Id == sale.Id);
        Assert.Equal(sale.Id, (await SearchAsync(staff, sale.InvoiceNumber)).Invoices[0].Id); // exact number first
        Assert.Equal(payment.Id, (await SearchAsync(staff, payment.ReceiptNumber)).Receipts[0].Id);
        Assert.Equal(quotation.Id, (await SearchAsync(staff, quotation.QuotationNumber)).Quotations[0].Id);

        // A phone number typed with spaces still finds the customer.
        var phone = customer.Phone;
        var spaced = phone[..5] + " " + phone[5..];
        Assert.Contains((await SearchAsync(staff, spaced)).Customers, c => c.Id == customer.Id);
    }

    [Fact]
    public async Task Never_returns_cost_price_even_to_an_admin()
    {
        var admin = await ClientAsync(Roles.Admin);
        var item = await admin.NewItemAsync();
        var json = await admin.GetStringAsync($"{Url}?q={item.Code}");
        Assert.DoesNotContain("cost", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Returns_at_most_five_of_each_kind()
    {
        var admin = await ClientAsync(Roles.Admin);
        var token = BusinessData.LetterToken();
        for (var i = 0; i < 7; i++)
        {
            await admin.NewCustomerAsync($"Many {token} {i}");
        }
        var result = await SearchAsync(admin, token);
        Assert.Equal(SearchResponse.MaxPerKind, result.Customers.Count);
    }

    [Fact]
    public async Task Another_business_data_is_never_found()
    {
        var mine = await ClientAsync(Roles.Admin);
        var token = BusinessData.LetterToken();
        await mine.NewCustomerAsync("Secret " + token);

        var superAdmin = await factory.CreateAuthorizedClientAsync(await factory.GetSuperAdminAsync());
        var code = "biz-" + Guid.NewGuid().ToString("N")[..10];
        var created = await superAdmin.PostAsJsonAsync("/api/v1/tenants",
            new CreateTenantRequest(code, "Business " + code, "owner", "Owner", AuthTestHelpers.DefaultPassword));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var other = await factory.CreateAuthorizedClientAsync(
            new TestUser(Guid.Empty, "owner", AuthTestHelpers.DefaultPassword, Roles.Admin, code));

        var result = await SearchAsync(other, token);
        Assert.Empty(result.Customers);
        Assert.Contains((await SearchAsync(mine, token)).Customers, c => c.Name == "Secret " + token);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("  b  ")]
    public async Task Refuses_less_than_two_characters(string q)
    {
        var response = await (await ClientAsync()).GetAsync($"{Url}?q={Uri.EscapeDataString(q)}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("at least 2", string.Join(" ", problem!.Errors.SelectMany(e => e.Value)));
    }

    [Fact]
    public async Task Refuses_a_text_that_is_too_long_and_a_missing_text()
    {
        var client = await ClientAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Url}?q={new string('x', 101)}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url)).StatusCode);
    }

    [Fact]
    public async Task Wildcards_are_plain_text()
    {
        var result = await SearchAsync(await ClientAsync(), "%%");
        Assert.Empty(result.Customers);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task Needs_a_login_and_is_not_for_the_super_admin()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync($"{Url}?q=ab")).StatusCode);
        var superAdmin = await factory.CreateAuthorizedClientAsync(await factory.GetSuperAdminAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await superAdmin.GetAsync($"{Url}?q=ab")).StatusCode);
    }
}
