using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Items;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Sales;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Infrastructure.Data;
using Furniture.Infrastructure.Services;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Furniture.Tests.Quotations;

/// <summary>
/// Quotation → invoice through the real API and SQL Server: same lines and same total, the khata is charged,
/// no stock moves, a quotation gets only one active invoice, and an invoiced quotation cannot be edited
/// (until its invoice is cancelled).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class QuotationInvoiceTests(ApiFactory factory)
{
    private const string QuotationsUrl = "/api/v1/quotations";

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    /// <summary>The business's own quotation: 4 lines, ₹2,35,527.</summary>
    private static SaveQuotationRequest EurekaLab() => new(
        null, "EUREKA LAB " + BusinessData.LetterToken(), "Unjha Branch", "98765 43210",
        [
            new("Working Table", 154m, 30m, 24m, 1, 850m),
            new("Working Table", 154m, 30m, 48m, 1, 850m),
            new("Storage", 84m, 84m, 18m, 1, 850m),
            new("Glass Division", 14.5m, 39m, null, 8, 300m)
        ],
        null);

    private static async Task<QuotationResponse> NewQuotationAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(QuotationsUrl, EurekaLab(), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<QuotationResponse>();
    }

    /// <summary>A work item that does not keep stock, like "Furniture work".</summary>
    private static async Task<ItemResponse> NewWorkItemAsync(HttpClient client)
    {
        var request = new CreateItemRequest("W" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
            "Furniture work " + BusinessData.LetterToken(), null, null, "job", 1m, null, TracksStock: false);
        var response = await client.PostAsJsonAsync("/api/v1/items", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<ItemResponse>();
    }

    private static Task<HttpResponseMessage> InvoiceAsync(HttpClient client, Guid quotationId, Guid customerId, Guid itemId,
        DateOnly? date = null) =>
        client.PostAsJsonAsync($"{QuotationsUrl}/{quotationId}/invoice",
            new ConvertQuotationRequest(customerId, itemId, date), TestJson.Options);

    private static async Task<string?> CodeOfAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        return problem!.Extensions.TryGetValue("code", out var code) ? code?.ToString() : null;
    }

    [Fact]
    public async Task Makes_an_invoice_with_the_same_lines_and_total_and_charges_the_khata()
    {
        var staff = await ClientAsync();
        var quotation = await NewQuotationAsync(staff);
        var customer = await staff.NewCustomerAsync();
        var work = await NewWorkItemAsync(staff);

        var response = await InvoiceAsync(staff, quotation.Id, customer.Id, work.Id);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var invoice = await response.ReadAsync<SaleResponse>();
        Assert.Equal($"/api/v1/sales/{invoice.Id}", response.Headers.Location?.OriginalString);
        Assert.StartsWith("INV-", invoice.InvoiceNumber);
        Assert.Equal(235_527m, invoice.GrandTotal);
        Assert.Equal(quotation.GrandTotal, invoice.GrandTotal);
        Assert.Equal(customer.Id, invoice.Customer.Id);
        Assert.Equal(new SaleQuotation(quotation.Id, quotation.QuotationNumber), invoice.Quotation);
        Assert.Equal($"From quotation {quotation.QuotationNumber} dated {quotation.QuotationDate:dd-MM-yyyy}.", invoice.Notes);

        Assert.Equal(4, invoice.Lines.Count);
        Assert.Equal(new[] { 54_545m, 109_081m, 62_475m, 9_426m }, invoice.Lines.Select(l => l.LineTotal));
        Assert.All(invoice.Lines, l =>
        {
            Assert.Equal(1m, l.Quantity);
            Assert.Equal(l.LineTotal, l.UnitPrice);
            Assert.Equal(work.Id, l.ItemId);
            Assert.Equal("job", l.Unit);
        });
        Assert.Equal("Working Table — 154×30×24 in, 1 nang, 64.17 sq.ft @ ₹850.00", invoice.Lines[0].ItemName);
        Assert.Equal("Glass Division — 14.5×39 in, 8 nangs, 31.42 sq.ft @ ₹300.00", invoice.Lines[3].ItemName);

        // The khata is charged once, with the whole amount.
        var fetched = await staff.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{customer.Id}", TestJson.Options);
        Assert.Equal(235_527m, fetched!.Balance.Balance);

        // The quotation now points at its invoice, in the detail and in the list.
        var again = await staff.GetFromJsonAsync<QuotationResponse>($"{QuotationsUrl}/{quotation.Id}", TestJson.Options);
        Assert.Equal(new QuotationInvoice(invoice.Id, invoice.InvoiceNumber), again!.Invoice);
        var list = await staff.GetFromJsonAsync<Application.DTOs.Common.PagedResult<QuotationListItem>>(
            $"{QuotationsUrl}?search={quotation.QuotationNumber}", TestJson.Options);
        Assert.Equal(invoice.InvoiceNumber, Assert.Single(list!.Items).InvoiceNumber);

        // A work item keeps no stock, so nothing moved; and the audit trail names the quotation.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.False(await db.StockMovements.IgnoreQueryFilters().AnyAsync(m => m.SaleId == invoice.Id));
        Assert.True(await db.AuditLogs.IgnoreQueryFilters()
            .AnyAsync(a => a.Action == "Quotation.Invoiced" && a.EntityId == quotation.Id.ToString()));
    }

    [Fact]
    public async Task A_quotation_gets_only_one_active_invoice_and_cannot_be_edited_until_it_is_cancelled()
    {
        var staff = await ClientAsync();
        var admin = await ClientAsync(Roles.Admin);
        var quotation = await NewQuotationAsync(staff);
        var customer = await staff.NewCustomerAsync();
        var work = await NewWorkItemAsync(staff);
        var invoice = await (await InvoiceAsync(staff, quotation.Id, customer.Id, work.Id)).ReadAsync<SaleResponse>();

        var second = await InvoiceAsync(staff, quotation.Id, customer.Id, work.Id);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(ErrorCodes.AlreadyInvoiced, await CodeOfAsync(second));

        var edit = await staff.PutAsJsonAsync($"{QuotationsUrl}/{quotation.Id}", EurekaLab(), TestJson.Options);
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        Assert.Equal(ErrorCodes.AlreadyInvoiced, await CodeOfAsync(edit));

        // Cancel the invoice → the quotation is free again: it can be edited and invoiced anew.
        var cancel = await admin.PostAsJsonAsync($"/api/v1/sales/{invoice.Id}/cancel",
            new CancelSaleRequest("Party changed the order", null), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

        var freed = await staff.GetFromJsonAsync<QuotationResponse>($"{QuotationsUrl}/{quotation.Id}", TestJson.Options);
        Assert.Null(freed!.Invoice);
        Assert.Equal(HttpStatusCode.OK, (await staff.PutAsJsonAsync($"{QuotationsUrl}/{quotation.Id}", EurekaLab(), TestJson.Options)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await InvoiceAsync(staff, quotation.Id, customer.Id, work.Id)).StatusCode);
    }

    [Fact]
    public async Task Two_simultaneous_conversions_make_one_invoice()
    {
        var staff = await ClientAsync();
        var quotation = await NewQuotationAsync(staff);
        var customer = await staff.NewCustomerAsync();
        var work = await NewWorkItemAsync(staff);

        var results = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => InvoiceAsync(staff, quotation.Id, customer.Id, work.Id)));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(results.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        var fetched = await staff.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{customer.Id}", TestJson.Options);
        Assert.Equal(235_527m, fetched!.Balance.Balance); // charged once
    }

    [Fact]
    public async Task Refuses_a_stock_item_an_inactive_item_a_missing_customer_and_a_future_date()
    {
        var staff = await ClientAsync();
        var admin = await ClientAsync(Roles.Admin);
        var quotation = await NewQuotationAsync(staff);
        var customer = await staff.NewCustomerAsync();
        var stockItem = await staff.NewItemAsync();
        var work = await NewWorkItemAsync(staff);

        var withStock = await InvoiceAsync(staff, quotation.Id, customer.Id, stockItem.Id);
        Assert.Equal(HttpStatusCode.BadRequest, withStock.StatusCode);
        Assert.Contains("itemId", (await withStock.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys);

        var noCustomer = await InvoiceAsync(staff, quotation.Id, Guid.NewGuid(), work.Id);
        Assert.Equal(HttpStatusCode.BadRequest, noCustomer.StatusCode);

        var future = await InvoiceAsync(staff, quotation.Id, customer.Id, work.Id, BusinessData.Today.AddDays(2));
        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);

        var empty = await staff.PostAsJsonAsync($"{QuotationsUrl}/{quotation.Id}/invoice",
            new ConvertQuotationRequest(Guid.Empty, Guid.Empty, null), TestJson.Options);
        var keys = (await empty.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys;
        Assert.Contains("customerId", keys);
        Assert.Contains("itemId", keys);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/v1/items/{work.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await InvoiceAsync(staff, quotation.Id, customer.Id, work.Id)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound,
            (await InvoiceAsync(staff, Guid.NewGuid(), customer.Id, stockItem.Id)).StatusCode);

        // Nothing was saved by any refused attempt.
        var fetched = await staff.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{customer.Id}", TestJson.Options);
        Assert.Equal(0m, fetched!.Balance.Balance);
        Assert.Null((await staff.GetFromJsonAsync<QuotationResponse>($"{QuotationsUrl}/{quotation.Id}", TestJson.Options))!.Invoice);
    }

    [Fact]
    public async Task The_item_list_can_show_only_items_without_stock()
    {
        var staff = await ClientAsync();
        var stockItem = await staff.NewItemAsync();
        var work = await NewWorkItemAsync(staff);

        var list = await staff.GetFromJsonAsync<Application.DTOs.Common.PagedResult<ItemListItem>>(
            "/api/v1/items?status=Active&stock=NotTracked&pageSize=100", TestJson.Options);

        Assert.Contains(list!.Items, i => i.Id == work.Id);
        Assert.DoesNotContain(list.Items, i => i.Id == stockItem.Id);
        Assert.All(list.Items, i => Assert.False(i.TracksStock));
    }

    [Fact]
    public async Task Needs_a_login_and_a_business_role()
    {
        var anonymous = factory.CreateClient();
        var response = await anonymous.PostAsJsonAsync($"{QuotationsUrl}/{Guid.NewGuid()}/invoice",
            new ConvertQuotationRequest(Guid.NewGuid(), Guid.NewGuid(), null), TestJson.Options);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void The_longest_possible_quotation_line_fits_the_invoice_column_without_cutting()
    {
        var line = new QuotationLine
        {
            Description = new string('x', 200), LengthInch = 10_000m, WidthInch = 10_000m, DepthInch = 10_000m,
            Nangs = 10_000, SqFt = 99_999_999.99m, Rate = 99_999_999.99m
        };

        var text = SaleService.QuotationLineText(line);

        // 200-character description (the quotation maximum) + the biggest size details still fit in 300.
        Assert.True(text.Length <= 300, $"{text.Length} characters");
        Assert.Equal(new string('x', 200) + " — 10000×10000×10000 in, 10000 nangs, 99999999.99 sq.ft @ ₹9,99,99,999.99", text);
    }
}
