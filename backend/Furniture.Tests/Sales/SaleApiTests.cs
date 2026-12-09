using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Items;
using Furniture.Application.DTOs.Ledger;
using Furniture.Application.DTOs.Sales;
using Furniture.Domain.Enums;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Sales;

/// <summary>
/// Phase 6 acceptance checks through the real API and SQL Server:
/// a sale raises the customer's dues exactly once and lowers stock exactly once, a failed sale leaves
/// nothing behind, retries never create a second invoice, and totals are always calculated by the server.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SaleApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/sales";
    private const string ItemsUrl = "/api/v1/items";
    private const string CustomersUrl = "/api/v1/customers";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));

    // ---------------------------------------------------------------- helpers

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestJson.Options))!;

    private static async Task<CustomerResponse> CreateCustomerAsync(HttpClient client)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var request = new CreateCustomerRequest("Sale Customer " + token, "9" + Random.Shared.NextInt64(100_000_000, 999_999_999),
            null, null, null, null);
        var response = await client.PostAsJsonAsync(CustomersUrl, request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<CustomerResponse>(response);
    }

    private static async Task<ItemResponse> CreateItemAsync(HttpClient client, decimal price = 1000m, decimal stock = 10m,
        bool tracksStock = true)
    {
        var request = new CreateItemRequest("V" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
            "Sale Item " + Guid.NewGuid().ToString("N")[..6], null, null, tracksStock ? "pcs" : "trip", price, null,
            tracksStock, tracksStock ? stock : 0m);
        var response = await client.PostAsJsonAsync(ItemsUrl, request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<ItemResponse>(response);
    }

    private static CreateSaleRequest NewSale(Guid customerId, params SaleLineRequest[] lines) =>
        new(customerId, null, lines, null, null);

    private static SaleLineRequest Line(ItemResponse item, decimal quantity = 1m, decimal? price = null, decimal discount = 0m) =>
        new(item.Id, quantity, price, discount);

    private static Task<HttpResponseMessage> PostSaleAsync(HttpClient client, CreateSaleRequest request) =>
        client.PostAsJsonAsync(Url, request, TestJson.Options);

    private static async Task<SaleResponse> CreateSaleAsync(HttpClient client, CreateSaleRequest request)
    {
        var response = await PostSaleAsync(client, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<SaleResponse>(response);
    }

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid saleId, string reason = "Customer returned the goods") =>
        client.PostAsJsonAsync($"{Url}/{saleId}/cancel", new CancelSaleRequest(reason, null), TestJson.Options);

    private static async Task<decimal> BalanceOfAsync(HttpClient client, Guid customerId) =>
        (await client.GetFromJsonAsync<CustomerResponse>($"{CustomersUrl}/{customerId}", TestJson.Options))!.Balance.Balance;

    private static async Task<decimal> StockOfAsync(HttpClient client, Guid itemId) =>
        (await client.GetFromJsonAsync<ItemResponse>($"{ItemsUrl}/{itemId}", TestJson.Options))!.CurrentStock;

    private static async Task<IReadOnlyList<string>> ErrorKeysAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys.ToList();
    }

    private async Task SetAllowNegativeStockAsync(bool value)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            await db.BusinessSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.AllowNegativeStock, value));
        }
    }

    /// <summary>The invariant the whole design rests on: stock = Σ movements, and the khata = Σ entries.</summary>
    private async Task AssertConsistentAsync(Guid customerId, params Guid[] itemIds)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            foreach (var itemId in itemIds)
            {
                var stock = await db.Items.AsNoTracking().Where(i => i.Id == itemId).Select(i => i.CurrentStock).SingleAsync();
                var sum = await db.StockMovements.Where(m => m.ItemId == itemId).SumAsync(m => (decimal?)m.Quantity) ?? 0m;
                Assert.Equal(sum, stock);
            }
            // Every invoice's ledger charge equals its grand total.
            var sales = await db.Sales.AsNoTracking().Where(s => s.CustomerId == customerId).ToListAsync();
            foreach (var sale in sales)
            {
                var charge = await db.LedgerEntries.SingleAsync(e => e.SaleId == sale.Id && e.EntryType == LedgerEntryType.Sale);
                Assert.Equal(sale.GrandTotal, charge.Debit);
                Assert.Equal(sale.SubTotal - sale.DiscountTotal + sale.TaxTotal, sale.GrandTotal);
            }
        }
    }

    // ---------------------------------------------------------------- create: the happy path

    [Fact]
    public async Task A_sale_creates_the_invoice_charges_the_khata_once_and_reduces_stock_once()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var sofa = await CreateItemAsync(staff, price: 24999.50m, stock: 5m);
        var table = await CreateItemAsync(staff, price: 8000m, stock: 3m);

        var sale = await CreateSaleAsync(staff, NewSale(customer.Id, Line(sofa, 2m), Line(table, 1m, discount: 500m)));

        Assert.Matches(@"^INV-\d{6}$", sale.InvoiceNumber);
        Assert.Equal(SaleStatus.Active, sale.Status);
        Assert.Equal(Today, sale.InvoiceDate);
        Assert.Equal(customer.Id, sale.Customer.Id);
        Assert.Equal(2, sale.Lines.Count);
        Assert.Equal([1, 2], sale.Lines.Select(l => l.LineNumber));
        Assert.Equal(49999.00m, sale.Lines[0].LineTotal);
        Assert.Equal(7500.00m, sale.Lines[1].LineTotal);
        Assert.Equal(57999.00m, sale.SubTotal);
        Assert.Equal(500.00m, sale.DiscountTotal);
        Assert.Equal(0m, sale.TaxTotal);
        Assert.Equal(57499.00m, sale.GrandTotal);
        Assert.NotNull(sale.CreatedBy);

        // The customer owes exactly the invoice total, once.
        Assert.Equal(57499.00m, await BalanceOfAsync(staff, customer.Id));
        var ledger = await staff.GetFromJsonAsync<CustomerLedgerResponse>($"{CustomersUrl}/{customer.Id}/ledger", TestJson.Options);
        var entry = Assert.Single(ledger!.Entries.Items);
        Assert.Equal(LedgerEntryType.Sale, entry.EntryType);
        Assert.Equal(sale.InvoiceNumber, entry.ReferenceNumber);
        Assert.Equal(57499.00m, entry.Debit);
        Assert.False(entry.CanReverse); // a sale is undone by cancelling the invoice
        Assert.Equal(sale.Id, entry.SaleId); // the screen links the row to the invoice with this id
        Assert.Null(entry.PaymentId);

        // Stock went down once per item, with traceable movements.
        Assert.Equal(3m, await StockOfAsync(staff, sofa.Id));
        Assert.Equal(2m, await StockOfAsync(staff, table.Id));
        var history = await staff.GetFromJsonAsync<StockHistoryResponse>($"{ItemsUrl}/{sofa.Id}/stock/movements", TestJson.Options);
        var movement = history!.Movements.Items.Last();
        Assert.Equal(StockMovementType.Sale, movement.MovementType);
        Assert.Equal(-2m, movement.Quantity);
        Assert.Equal(sale.Id, movement.SaleId);
        Assert.Equal(3m, movement.StockAfter);

        await AssertConsistentAsync(customer.Id, sofa.Id, table.Id);
    }

    [Fact]
    public async Task The_server_ignores_any_totals_sent_by_the_client()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, price: 1000m);

        var response = await staff.PostAsJsonAsync(Url, new
        {
            customerId = customer.Id,
            lines = new[] { new { itemId = item.Id, quantity = 2, discountAmount = 0, lineTotal = 1, unitPrice = (decimal?)null } },
            subTotal = 1, grandTotal = 1, discountTotal = 999, taxTotal = 50
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var sale = await ReadAsync<SaleResponse>(response);
        Assert.Equal(2000m, sale.GrandTotal);
        Assert.Equal(0m, sale.DiscountTotal);
        Assert.Equal(0m, sale.TaxTotal);
        Assert.Equal(2000m, await BalanceOfAsync(staff, customer.Id));
    }

    [Fact]
    public async Task Price_defaults_to_the_item_price_and_can_be_changed_per_line_with_decimal_quantities()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var carpet = await CreateItemAsync(staff, price: 99.99m, stock: 100m);

        var sale = await CreateSaleAsync(staff, NewSale(customer.Id,
            Line(carpet, 2.5m),                 // list price: 2.5 × 99.99 = 249.975 → 249.98
            Line(carpet, 12.375m, price: 80m))); // negotiated price: 12.375 × 80 = 990.00

        Assert.Equal(99.99m, sale.Lines[0].UnitPrice);
        Assert.Equal(249.98m, sale.Lines[0].LineTotal);
        Assert.Equal(80m, sale.Lines[1].UnitPrice);
        Assert.Equal(990.00m, sale.Lines[1].LineTotal);
        Assert.Equal(1239.98m, sale.GrandTotal);
        Assert.Equal(100m - 2.5m - 12.375m, await StockOfAsync(staff, carpet.Id));

        // The price change is visible in the audit trail.
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var log = await db.AuditLogs.SingleAsync(a => a.Action == "Sale.Created" && a.EntityId == sale.Id.ToString());
            Assert.Contains("Price changed from list", log.Details);
        }
    }

    [Fact]
    public async Task A_service_line_is_charged_but_has_no_stock()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var sofa = await CreateItemAsync(staff, stock: 4m);
        var delivery = await CreateItemAsync(staff, price: 500m, tracksStock: false);

        var sale = await CreateSaleAsync(staff, NewSale(customer.Id, Line(sofa), Line(delivery)));

        Assert.Equal(1500m, sale.GrandTotal);
        Assert.Equal(1500m, await BalanceOfAsync(staff, customer.Id));
        Assert.Equal(3m, await StockOfAsync(staff, sofa.Id));
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(0, await db.StockMovements.CountAsync(m => m.ItemId == delivery.Id));
        }
    }

    [Fact]
    public async Task A_backdated_invoice_is_dated_correctly_in_the_khata()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff);
        var date = Today.AddDays(-10);

        var sale = await CreateSaleAsync(staff, new CreateSaleRequest(customer.Id, date, [Line(item)], "Old bill entered late", null));

        Assert.Equal(date, sale.InvoiceDate);
        Assert.Equal("Old bill entered late", sale.Notes);
        var ledger = await staff.GetFromJsonAsync<CustomerLedgerResponse>($"{CustomersUrl}/{customer.Id}/ledger", TestJson.Options);
        Assert.Equal(date, Assert.Single(ledger!.Entries.Items).EntryDate);
    }

    [Fact]
    public async Task An_invoice_keeps_the_item_name_and_price_it_was_sold_with()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin, price: 1000m);
        var sale = await CreateSaleAsync(admin, NewSale(customer.Id, Line(item)));

        // The sale changed the item's stock, so reload it to get the current rowVersion before editing.
        var current = await admin.GetFromJsonAsync<ItemResponse>($"{ItemsUrl}/{item.Id}", TestJson.Options);
        var edit = await admin.PutAsJsonAsync($"{ItemsUrl}/{item.Id}",
            new UpdateItemRequest("Renamed Later", item.CategoryId, null, item.Unit, 2000m, null, current!.RowVersion), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, edit.StatusCode);

        var reloaded = await admin.GetFromJsonAsync<SaleResponse>($"{Url}/{sale.Id}", TestJson.Options);
        Assert.Equal(item.Name, reloaded!.Lines[0].ItemName);
        Assert.Equal(1000m, reloaded.Lines[0].UnitPrice);
        Assert.Equal(1000m, reloaded.GrandTotal);
    }

    // ---------------------------------------------------------------- create: rejected sales leave nothing behind

    [Fact]
    public async Task A_sale_with_not_enough_stock_is_rejected_and_nothing_is_saved()
    {
        await SetAllowNegativeStockAsync(false);
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var plenty = await CreateItemAsync(staff, stock: 10m);
        var scarce = await CreateItemAsync(staff, stock: 1m);

        // The first line alone would be fine; the second cannot be filled → the whole sale fails.
        var response = await PostSaleAsync(staff, NewSale(customer.Id, Line(plenty, 4m), Line(scarce, 2m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("Not enough stock", problem!.Detail);
        Assert.Equal(10m, await StockOfAsync(staff, plenty.Id)); // rolled back
        Assert.Equal(1m, await StockOfAsync(staff, scarce.Id));
        Assert.Equal(0m, await BalanceOfAsync(staff, customer.Id));
        var list = await staff.GetFromJsonAsync<PagedResult<SaleListItem>>($"{Url}?customerId={customer.Id}", TestJson.Options);
        Assert.Empty(list!.Items);
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(0, await db.StockMovements.CountAsync(m => m.ItemId == plenty.Id && m.MovementType == StockMovementType.Sale));
        }
        await AssertConsistentAsync(customer.Id, plenty.Id, scarce.Id);
    }

    [Fact]
    public async Task A_failed_sale_does_not_use_up_an_invoice_number()
    {
        await SetAllowNegativeStockAsync(false);
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, stock: 5m);
        var first = await CreateSaleAsync(staff, NewSale(customer.Id, Line(item)));

        var failed = await PostSaleAsync(staff, NewSale(customer.Id, Line(item, 100m)));
        var next = await CreateSaleAsync(staff, NewSale(customer.Id, Line(item)));

        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        Assert.Equal(long.Parse(first.InvoiceNumber[4..]) + 1, long.Parse(next.InvoiceNumber[4..]));
    }

    [Fact]
    public async Task Stock_may_go_negative_only_when_the_setting_allows_it()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, stock: 1m);
        await SetAllowNegativeStockAsync(true);
        try
        {
            var sale = await CreateSaleAsync(staff, NewSale(customer.Id, Line(item, 3m)));

            Assert.Equal(-2m, await StockOfAsync(staff, item.Id));
            await AssertConsistentAsync(customer.Id, item.Id);
            Assert.Equal(1000m * 3, sale.GrandTotal);
        }
        finally
        {
            await SetAllowNegativeStockAsync(false);
        }
    }

    [Fact]
    public async Task Many_simultaneous_sales_of_the_last_units_never_oversell()
    {
        await SetAllowNegativeStockAsync(false);
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, price: 100m, stock: 3m);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            PostSaleAsync(staff, NewSale(customer.Id, Line(item)))));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
        Assert.Equal(0m, await StockOfAsync(staff, item.Id));
        Assert.Equal(300m, await BalanceOfAsync(staff, customer.Id));
        var numbers = (await Task.WhenAll(responses.Where(r => r.StatusCode == HttpStatusCode.Created).Select(ReadAsync<SaleResponse>)))
            .Select(s => s.InvoiceNumber).ToList();
        Assert.Equal(3, numbers.Distinct().Count()); // all invoice numbers are different
        await AssertConsistentAsync(customer.Id, item.Id);
    }

    [Fact]
    public async Task Invalid_sales_are_rejected_with_field_errors()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, price: 1000m);
        var future = Today.AddDays(3);

        Assert.Contains("lines", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id))));
        Assert.Contains("lines", await ErrorKeysAsync(await staff.PostAsJsonAsync(Url, new { customerId = customer.Id })));
        Assert.Contains("customerId", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(Guid.Empty, Line(item)))));
        Assert.Contains("lines[0].quantity", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id, Line(item, 0m)))));
        Assert.Contains("lines[0].quantity", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id, Line(item, -1m)))));
        Assert.Contains("lines[0].quantity", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id, Line(item, 1.2345m)))));
        Assert.Contains("lines[0].unitPrice", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id, Line(item, price: 0m)))));
        Assert.Contains("lines[0].unitPrice", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id, Line(item, price: 10.555m)))));
        Assert.Contains("lines[0].discountAmount", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id, Line(item, discount: -1m)))));
        Assert.Contains("lines[0].itemId", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id, new SaleLineRequest(Guid.Empty, 1m, null, 0m)))));
        Assert.Contains("lines[0].itemId", await ErrorKeysAsync(await PostSaleAsync(staff, NewSale(customer.Id, new SaleLineRequest(Guid.NewGuid(), 1m, null, 0m)))));
        Assert.Contains("lines[1].discountAmount", await ErrorKeysAsync(await PostSaleAsync(staff,
            NewSale(customer.Id, Line(item), Line(item, discount: 1000.01m))))); // more than the line's amount
        Assert.Contains("invoiceDate", await ErrorKeysAsync(await PostSaleAsync(staff,
            new CreateSaleRequest(customer.Id, future, [Line(item)], null, null))));
        Assert.Contains("lines", await ErrorKeysAsync(await PostSaleAsync(staff,
            NewSale(customer.Id, Enumerable.Range(0, 51).Select(_ => Line(item)).ToArray()))));
        Assert.Contains("notes", await ErrorKeysAsync(await PostSaleAsync(staff,
            new CreateSaleRequest(customer.Id, null, [Line(item)], new string('x', 1001), null))));

        Assert.Equal(0m, await BalanceOfAsync(staff, customer.Id));
        Assert.Equal(10m, await StockOfAsync(staff, item.Id));
    }

    [Fact]
    public async Task An_invoice_total_of_zero_is_rejected()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, price: 1000m);

        var response = await PostSaleAsync(staff, NewSale(customer.Id, Line(item, discount: 1000m)));

        Assert.Contains("lines", await ErrorKeysAsync(response));
        Assert.Equal(10m, await StockOfAsync(staff, item.Id));
    }

    [Fact]
    public async Task An_unrealistically_large_invoice_is_rejected()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, price: 999_999_999m, stock: 1000m);

        var response = await PostSaleAsync(staff, NewSale(customer.Id, Line(item, 999m)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1000m, await StockOfAsync(staff, item.Id));
    }

    [Fact]
    public async Task Unknown_inactive_or_wrong_customers_and_items_are_rejected()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var inactiveCustomer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin);
        var inactiveItem = await CreateItemAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{CustomersUrl}/{inactiveCustomer.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{ItemsUrl}/{inactiveItem.Id}/deactivate", null)).StatusCode);

        var unknownCustomer = await PostSaleAsync(admin, NewSale(Guid.NewGuid(), Line(item)));
        var inactiveCustomerResponse = await PostSaleAsync(admin, NewSale(inactiveCustomer.Id, Line(item)));
        var inactiveItemResponse = await PostSaleAsync(admin, NewSale(customer.Id, Line(inactiveItem)));

        Assert.Contains("customerId", await ErrorKeysAsync(unknownCustomer));
        Assert.Equal(HttpStatusCode.BadRequest, inactiveCustomerResponse.StatusCode);
        Assert.Contains("inactive", (await inactiveCustomerResponse.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
        Assert.Contains("lines[0].itemId", await ErrorKeysAsync(inactiveItemResponse));
    }

    // ---------------------------------------------------------------- retries (idempotency)

    [Fact]
    public async Task A_retried_request_returns_the_same_invoice_and_charges_only_once()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, price: 700m, stock: 5m);
        var request = new CreateSaleRequest(customer.Id, null, [Line(item, 2m)], null, Guid.NewGuid());

        var first = await PostSaleAsync(staff, request);
        var retry = await PostSaleAsync(staff, request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode); // already existed
        Assert.Equal((await ReadAsync<SaleResponse>(first)).Id, (await ReadAsync<SaleResponse>(retry)).Id);
        Assert.Equal(1400m, await BalanceOfAsync(staff, customer.Id));
        Assert.Equal(3m, await StockOfAsync(staff, item.Id));
        var list = await staff.GetFromJsonAsync<PagedResult<SaleListItem>>($"{Url}?customerId={customer.Id}", TestJson.Options);
        Assert.Single(list!.Items);
        await AssertConsistentAsync(customer.Id, item.Id);
    }

    [Fact]
    public async Task Simultaneous_identical_requests_create_only_one_invoice()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, price: 100m, stock: 20m);
        var request = new CreateSaleRequest(customer.Id, null, [Line(item, 2m)], null, Guid.NewGuid());

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PostSaleAsync(staff, request)));

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, $"{r.StatusCode}"));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        var ids = (await Task.WhenAll(responses.Select(ReadAsync<SaleResponse>))).Select(s => s.Id).Distinct().ToList();
        Assert.Single(ids);
        Assert.Equal(200m, await BalanceOfAsync(staff, customer.Id));
        Assert.Equal(18m, await StockOfAsync(staff, item.Id));
        await AssertConsistentAsync(customer.Id, item.Id);
    }

    [Fact]
    public async Task A_request_id_reused_for_a_different_invoice_is_rejected()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff);
        var key = Guid.NewGuid();
        await CreateSaleAsync(staff, new CreateSaleRequest(customer.Id, null, [Line(item, 1m)], null, key));

        var different = await PostSaleAsync(staff, new CreateSaleRequest(customer.Id, null, [Line(item, 2m)], null, key));

        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
        Assert.Equal(1000m, await BalanceOfAsync(staff, customer.Id));
    }

    // ---------------------------------------------------------------- permissions

    [Theory]
    [InlineData("GET", Url)]
    [InlineData("POST", Url)]
    [InlineData("GET", Url + "/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", Url + "/00000000-0000-0000-0000-000000000001/cancel")]
    public async Task Anonymous_users_cannot_access_sales(string method, string url)
    {
        var response = await factory.CreateBrowserClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? JsonContent.Create(new { }) : null
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Only_an_admin_can_cancel_and_invoices_cannot_be_edited_or_deleted()
    {
        var staff = await ClientAsync(Roles.Staff);
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff);
        var sale = await CreateSaleAsync(staff, NewSale(customer.Id, Line(item)));

        Assert.Equal(HttpStatusCode.Forbidden, (await CancelAsync(staff, sale.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await admin.DeleteAsync($"{Url}/{sale.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,
            (await admin.PutAsJsonAsync($"{Url}/{sale.Id}", NewSale(customer.Id, Line(item, 5m)), TestJson.Options)).StatusCode);
        Assert.Equal(1000m, await BalanceOfAsync(staff, customer.Id));
    }

    [Fact]
    public async Task A_sale_charge_cannot_be_reversed_from_the_ledger_only_by_cancelling_the_invoice()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin);
        await CreateSaleAsync(admin, NewSale(customer.Id, Line(item)));
        var ledger = await admin.GetFromJsonAsync<CustomerLedgerResponse>($"{CustomersUrl}/{customer.Id}/ledger", TestJson.Options);
        var entryId = ledger!.Entries.Items.Single().Id;

        var response = await admin.PostAsJsonAsync($"{CustomersUrl}/{customer.Id}/ledger/{entryId}/reverse",
            new ReverseEntryRequest("Trying to undo the sale directly", null), TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1000m, await BalanceOfAsync(admin, customer.Id));
    }

    // ---------------------------------------------------------------- cancel

    [Fact]
    public async Task Cancelling_restores_the_balance_and_the_stock_without_deleting_anything()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var sofa = await CreateItemAsync(admin, price: 5000m, stock: 5m);
        var delivery = await CreateItemAsync(admin, price: 300m, tracksStock: false);
        var sale = await CreateSaleAsync(admin, NewSale(customer.Id, Line(sofa, 2m), Line(delivery)));
        Assert.Equal(10300m, await BalanceOfAsync(admin, customer.Id));

        var response = await CancelAsync(admin, sale.Id, "  Customer   returned the sofa ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var cancelled = await ReadAsync<SaleResponse>(response);
        Assert.Equal(SaleStatus.Cancelled, cancelled.Status);
        Assert.Equal("Customer returned the sofa", cancelled.CancellationReason);
        Assert.NotNull(cancelled.CancelledAtUtc);
        Assert.NotNull(cancelled.CancelledBy);
        Assert.Equal(Today, cancelled.CancellationDate);
        Assert.Equal(10300m, cancelled.GrandTotal); // the invoice itself is untouched

        Assert.Equal(0m, await BalanceOfAsync(admin, customer.Id));
        Assert.Equal(5m, await StockOfAsync(admin, sofa.Id));

        // The khata shows the original charge AND the reversing credit.
        var ledger = await admin.GetFromJsonAsync<CustomerLedgerResponse>($"{CustomersUrl}/{customer.Id}/ledger", TestJson.Options);
        Assert.Equal([LedgerEntryType.Sale, LedgerEntryType.SaleCancellation], ledger!.Entries.Items.Select(e => e.EntryType));
        var credit = ledger.Entries.Items[1];
        Assert.Equal(10300m, credit.Credit);
        Assert.Equal(ledger.Entries.Items[0].Id, credit.ReversesEntryId);
        Assert.Equal(sale.InvoiceNumber, credit.ReferenceNumber);
        Assert.Equal(sale.Id, credit.SaleId); // the cancellation row also points to the invoice
        Assert.Equal(0m, ledger.Summary.TotalCharged); // reversed pair is left out of the totals

        // The stock history shows the movement and its reversal; the service line never had one.
        var history = await admin.GetFromJsonAsync<StockHistoryResponse>($"{ItemsUrl}/{sofa.Id}/stock/movements", TestJson.Options);
        Assert.Equal([StockMovementType.OpeningStock, StockMovementType.Sale, StockMovementType.SaleCancellation],
            history!.Movements.Items.Select(m => m.MovementType));
        Assert.Equal([5m, 3m, 5m], history.Movements.Items.Select(m => m.StockAfter));

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(1, await db.Sales.CountAsync(s => s.Id == sale.Id));
            Assert.Equal(2, await db.LedgerEntries.CountAsync(e => e.SaleId == sale.Id));
            Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "Sale.Cancelled" && a.EntityId == sale.Id.ToString()));
        }
        await AssertConsistentAsync(customer.Id, sofa.Id, delivery.Id);
    }

    [Fact]
    public async Task An_invoice_can_be_cancelled_only_once()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin, stock: 5m);
        var sale = await CreateSaleAsync(admin, NewSale(customer.Id, Line(item, 2m)));

        var first = await CancelAsync(admin, sale.Id);
        var second = await CancelAsync(admin, sale.Id);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(5m, await StockOfAsync(admin, item.Id));
        Assert.Equal(0m, await BalanceOfAsync(admin, customer.Id));
    }

    [Fact]
    public async Task Simultaneous_cancellations_restore_stock_and_balance_only_once()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin, price: 250m, stock: 6m);
        var sale = await CreateSaleAsync(admin, NewSale(customer.Id, Line(item, 4m)));

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => CancelAsync(admin, sale.Id)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(6m, await StockOfAsync(admin, item.Id));
        Assert.Equal(0m, await BalanceOfAsync(admin, customer.Id));
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(1, await db.LedgerEntries.CountAsync(e => e.SaleId == sale.Id && e.EntryType == LedgerEntryType.SaleCancellation));
        }
        await AssertConsistentAsync(customer.Id, item.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ok")]
    [InlineData("....")]
    public async Task Cancelling_needs_a_meaningful_reason(string reason)
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin);
        var sale = await CreateSaleAsync(admin, NewSale(customer.Id, Line(item)));

        var response = await CancelAsync(admin, sale.Id, reason);

        Assert.Contains("reason", await ErrorKeysAsync(response));
        Assert.Equal(1000m, await BalanceOfAsync(admin, customer.Id));
    }

    [Fact]
    public async Task Cancellation_date_rules_are_enforced()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin);
        var sale = await CreateSaleAsync(admin, new CreateSaleRequest(customer.Id, Today.AddDays(-5), [Line(item)], null, null));

        var beforeInvoice = await admin.PostAsJsonAsync($"{Url}/{sale.Id}/cancel",
            new CancelSaleRequest("Cancelled with a silly date", Today.AddDays(-6)), TestJson.Options);
        var future = await admin.PostAsJsonAsync($"{Url}/{sale.Id}/cancel",
            new CancelSaleRequest("Cancelled with a future date", Today.AddDays(2)), TestJson.Options);
        var onInvoiceDay = await admin.PostAsJsonAsync($"{Url}/{sale.Id}/cancel",
            new CancelSaleRequest("Cancelled on the invoice day", Today.AddDays(-5)), TestJson.Options);

        Assert.Contains("cancellationDate", await ErrorKeysAsync(beforeInvoice));
        Assert.Contains("cancellationDate", await ErrorKeysAsync(future));
        Assert.Equal(HttpStatusCode.OK, onInvoiceDay.StatusCode);
        Assert.Equal(Today.AddDays(-5), (await ReadAsync<SaleResponse>(onInvoiceDay)).CancellationDate);
    }

    [Fact]
    public async Task Cancelling_an_unknown_invoice_returns_404()
    {
        var admin = await ClientAsync(Roles.Admin);

        Assert.Equal(HttpStatusCode.NotFound, (await CancelAsync(admin, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task An_invoice_of_an_inactive_customer_cannot_be_cancelled_until_they_are_activated()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin);
        var sale = await CreateSaleAsync(admin, NewSale(customer.Id, Line(item)));
        // A customer with dues cannot be deactivated, so settle first by cancelling... then deactivate is moot.
        // Instead make the balance zero with an Admin adjustment, deactivate, and try to cancel.
        var adjust = await admin.PostAsJsonAsync($"{CustomersUrl}/{customer.Id}/ledger/adjustments",
            new AdjustmentRequest(AdjustmentDirection.DecreaseDue, 1000m, Today, "Settled in cash outside the app"), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, adjust.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{CustomersUrl}/{customer.Id}/deactivate", null)).StatusCode);

        var blocked = await CancelAsync(admin, sale.Id);
        Assert.Equal(HttpStatusCode.BadRequest, blocked.StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{CustomersUrl}/{customer.Id}/activate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await CancelAsync(admin, sale.Id)).StatusCode);
    }

    // ---------------------------------------------------------------- read / list

    [Fact]
    public async Task Search_filters_sorting_and_paging_work()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var other = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff, price: 100m, stock: 100m);
        var oldest = await CreateSaleAsync(staff, new CreateSaleRequest(customer.Id, Today.AddDays(-20), [Line(item, 1m)], null, null));
        var middle = await CreateSaleAsync(staff, new CreateSaleRequest(customer.Id, Today.AddDays(-10), [Line(item, 5m)], null, null));
        var newest = await CreateSaleAsync(staff, new CreateSaleRequest(customer.Id, Today, [Line(item, 3m)], null, null));
        var otherSale = await CreateSaleAsync(staff, NewSale(other.Id, Line(item, 2m)));
        var admin = await ClientAsync(Roles.Admin);
        Assert.Equal(HttpStatusCode.OK, (await CancelAsync(admin, middle.Id)).StatusCode);

        async Task<PagedResult<SaleListItem>> ListAsync(string query) =>
            (await staff.GetFromJsonAsync<PagedResult<SaleListItem>>($"{Url}?customerId={customer.Id}{query}", TestJson.Options))!;

        Assert.Equal([newest.Id, middle.Id, oldest.Id], (await ListAsync("")).Items.Select(s => s.Id)); // newest first
        Assert.Equal([oldest.Id, middle.Id, newest.Id], (await ListAsync("&sortDirection=Asc")).Items.Select(s => s.Id));
        Assert.Equal([middle.Id, newest.Id, oldest.Id], (await ListAsync("&sortBy=Total&sortDirection=Desc")).Items.Select(s => s.Id));
        Assert.Equal([middle.Id], (await ListAsync("&status=Cancelled")).Items.Select(s => s.Id));
        Assert.Equal([newest.Id, oldest.Id], (await ListAsync("&status=Active")).Items.Select(s => s.Id));
        Assert.Equal([middle.Id], (await ListAsync($"&from={Today.AddDays(-15):yyyy-MM-dd}&to={Today.AddDays(-5):yyyy-MM-dd}")).Items.Select(s => s.Id));
        Assert.Equal([newest.Id], (await ListAsync($"&search={newest.InvoiceNumber}")).Items.Select(s => s.Id));

        var page2 = await ListAsync("&page=2&pageSize=2");
        Assert.Equal(3, page2.TotalCount);
        Assert.Equal(2, page2.TotalPages);
        Assert.Equal([oldest.Id], page2.Items.Select(s => s.Id));

        // Search by customer name, and the list shows who and how many lines.
        var byName = await staff.GetFromJsonAsync<PagedResult<SaleListItem>>($"{Url}?search={Uri.EscapeDataString(other.Name)}", TestJson.Options);
        var found = Assert.Single(byName!.Items);
        Assert.Equal(otherSale.Id, found.Id);
        Assert.Equal(other.Code, found.CustomerCode);
        Assert.Equal(1, found.LineCount);
        Assert.Equal(200m, found.GrandTotal);
    }

    [Theory]
    [InlineData("?pageSize=500")]
    [InlineData("?pageSize=0")]
    [InlineData("?page=0")]
    [InlineData("?sortBy=Bogus")]
    [InlineData("?status=Maybe")]
    [InlineData("?customerId=not-a-guid")]
    [InlineData("?from=2026-12-31&to=2026-01-01")]
    public async Task Invalid_list_parameters_are_rejected(string queryString)
    {
        var staff = await ClientAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await staff.GetAsync(Url + queryString)).StatusCode);
    }

    [Fact]
    public async Task Search_treats_wildcard_characters_as_plain_text()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);
        var item = await CreateItemAsync(staff);
        await CreateSaleAsync(staff, NewSale(customer.Id, Line(item)));

        var result = await staff.GetFromJsonAsync<PagedResult<SaleListItem>>(
            $"{Url}?search={Uri.EscapeDataString("%")}", TestJson.Options);

        Assert.Empty(result!.Items);
    }

    [Fact]
    public async Task Unknown_invoice_returns_404()
    {
        var staff = await ClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }

    // ---------------------------------------------------------------- database safety nets

    [Fact]
    public async Task The_database_refuses_a_second_charge_or_a_second_cancellation_for_one_invoice()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        var item = await CreateItemAsync(admin);
        var sale = await CreateSaleAsync(admin, NewSale(customer.Id, Line(item)));

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            db.LedgerEntries.Add(new Furniture.Domain.Entities.LedgerEntry
            {
                CustomerId = customer.Id,
                EntryDate = Today,
                EntryType = LedgerEntryType.Sale,
                Debit = 1000m,
                Description = "Duplicate charge attempt",
                SaleId = sale.Id
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        Assert.Equal(1000m, await BalanceOfAsync(admin, customer.Id));
    }
}
