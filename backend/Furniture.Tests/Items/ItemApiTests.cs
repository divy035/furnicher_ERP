using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Items;
using Furniture.Domain.Enums;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Items;

/// <summary>
/// Phase 5 acceptance checks (items and categories) through the real API and SQL Server:
/// duplicate item codes are rejected, input is validated, cost price is Admin-only,
/// items are never deleted, and edits cannot silently overwrite each other.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ItemApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/items";
    private const string CategoryUrl = "/api/v1/item-categories";

    // ---------------------------------------------------------------- helpers

    private static string UniqueCode() => "T" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();
    private static string UniqueName(string prefix = "Item") => $"{prefix} {Guid.NewGuid().ToString("N")[..8]}";

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static CreateItemRequest NewItem(string? code = null, string? name = null, Guid? categoryId = null,
        decimal price = 1000m, decimal? cost = null, bool tracksStock = true, decimal openingStock = 0m,
        string unit = "pcs") =>
        new(code ?? UniqueCode(), name ?? UniqueName(), categoryId, null, unit, price, cost, tracksStock, openingStock);

    private static async Task<ItemResponse> CreateAsync(HttpClient client, CreateItemRequest? request = null)
    {
        var response = await client.PostAsJsonAsync(Url, request ?? NewItem(), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ItemResponse>(TestJson.Options))!;
    }

    private static async Task<CategoryResponse> CreateCategoryAsync(HttpClient client, string? name = null)
    {
        var response = await client.PostAsJsonAsync(CategoryUrl, new CreateCategoryRequest(name ?? UniqueName("Cat")));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CategoryResponse>(TestJson.Options))!;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestJson.Options))!;

    private static async Task<IReadOnlyCollection<string>> ErrorFieldsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys.ToList();
    }

    private static UpdateItemRequest UpdateFrom(ItemResponse item, string? name = null, decimal? price = null,
        decimal? cost = null, Guid? categoryId = null) =>
        new(name ?? item.Name, categoryId ?? item.CategoryId, item.Description, item.Unit,
            price ?? item.SellingPrice, cost ?? item.CostPrice, item.RowVersion);

    // ---------------------------------------------------------------- create

    [Fact]
    public async Task Create_cleans_up_the_input_and_starts_active_with_zero_stock()
    {
        var client = await ClientAsync();

        var item = await CreateAsync(client, new CreateItemRequest(
            "  sofa 3s " + Guid.NewGuid().ToString("N")[..6], "  3-Seater   Sofa ", null, "Grey\r\nfabric", " Sq  Ft ", 24999.50m, null));

        Assert.StartsWith("SOFA-3S-", item.Code);
        Assert.Equal(item.Code, item.Code.ToUpperInvariant());
        Assert.Equal("3-Seater Sofa", item.Name);
        Assert.Equal("sq ft", item.Unit);
        Assert.Equal("Grey\nfabric", item.Description);
        Assert.Equal(24999.50m, item.SellingPrice);
        Assert.True(item.IsActive);
        Assert.True(item.TracksStock);
        Assert.Equal(0m, item.CurrentStock);
        Assert.False(string.IsNullOrEmpty(item.RowVersion));
    }

    [Fact]
    public async Task Duplicate_item_code_is_rejected_even_when_typed_differently()
    {
        var client = await ClientAsync();
        var code = UniqueCode();
        var first = await CreateAsync(client, NewItem(code: code));

        var sameLowercase = await client.PostAsJsonAsync(Url, NewItem(code: code.ToLowerInvariant()), TestJson.Options);
        var withSpaces = await client.PostAsJsonAsync(Url, NewItem(code: "  " + code + " "), TestJson.Options);

        Assert.Equal(HttpStatusCode.Conflict, sameLowercase.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, withSpaces.StatusCode);
        var problem = await sameLowercase.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains(first.Name, problem!.Detail);
    }

    [Fact]
    public async Task Only_one_of_many_simultaneous_requests_with_the_same_code_succeeds()
    {
        var client = await ClientAsync();
        var code = UniqueCode();

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
            client.PostAsJsonAsync(Url, NewItem(code: code), TestJson.Options)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(1, await db.Items.CountAsync(i => i.Code == code));
        }
    }

    [Theory]
    [InlineData("", "Name", 100, "pcs", "code")]
    [InlineData("A", "Name", 100, "pcs", "code")]
    [InlineData("BAD CODE#", "Name", 100, "pcs", "code")]
    [InlineData("OKCODE1", "", 100, "pcs", "name")]
    [InlineData("OKCODE1", "X", 100, "pcs", "name")]
    [InlineData("OKCODE1", "Name", 0, "pcs", "sellingPrice")]
    [InlineData("OKCODE1", "Name", -5, "pcs", "sellingPrice")]
    [InlineData("OKCODE1", "Name", 10.555, "pcs", "sellingPrice")]
    [InlineData("OKCODE1", "Name", 1000000000, "pcs", "sellingPrice")]
    [InlineData("OKCODE1", "Name", 100, "", "unit")]
    [InlineData("OKCODE1", "Name", 100, "pcs; DROP", "unit")]
    public async Task Invalid_items_are_rejected(string code, string name, decimal price, string unit, string field)
    {
        var client = await ClientAsync();

        var response = await client.PostAsJsonAsync(Url,
            new CreateItemRequest(code, name, null, null, unit, price, null), TestJson.Options);

        Assert.Contains(field, await ErrorFieldsAsync(response));
    }

    [Theory]
    [InlineData(-1, "openingStock")]
    [InlineData(1000001, "openingStock")]
    [InlineData(1.2345, "openingStock")]
    public async Task Invalid_opening_stock_is_rejected(decimal stock, string field)
    {
        var client = await ClientAsync(Roles.Admin);

        var response = await client.PostAsJsonAsync(Url, NewItem(openingStock: stock), TestJson.Options);

        Assert.Contains(field, await ErrorFieldsAsync(response));
    }

    [Fact]
    public async Task Negative_cost_price_is_rejected()
    {
        var admin = await ClientAsync(Roles.Admin);

        var response = await admin.PostAsJsonAsync(Url, NewItem(cost: -1m), TestJson.Options);

        Assert.Contains("costPrice", await ErrorFieldsAsync(response));
    }

    [Fact]
    public async Task Opening_stock_is_recorded_as_a_stock_movement()
    {
        var client = await ClientAsync();

        var item = await CreateAsync(client, NewItem(openingStock: 12.375m));

        Assert.Equal(12.375m, item.CurrentStock); // 3 decimals are kept
        var history = await client.GetFromJsonAsync<StockHistoryResponse>($"{Url}/{item.Id}/stock/movements", TestJson.Options);
        var movement = Assert.Single(history!.Movements.Items);
        Assert.Equal(StockMovementType.OpeningStock, movement.MovementType);
        Assert.Equal(12.375m, movement.Quantity);
        Assert.Equal(12.375m, movement.StockAfter);
    }

    [Fact]
    public async Task A_service_is_not_counted_in_stock()
    {
        var client = await ClientAsync();

        var withStock = await client.PostAsJsonAsync(Url, NewItem(tracksStock: false, openingStock: 5m), TestJson.Options);
        Assert.Contains("openingStock", await ErrorFieldsAsync(withStock));

        var service = await CreateAsync(client, NewItem(name: UniqueName("Delivery"), tracksStock: false, unit: "trip"));
        Assert.False(service.TracksStock);
        Assert.Equal(0m, service.CurrentStock);

        var receive = await client.PostAsJsonAsync($"{Url}/{service.Id}/stock/receive",
            new ReceiveStockRequest(5m, null, null), TestJson.Options);
        Assert.Equal(HttpStatusCode.BadRequest, receive.StatusCode);
    }

    [Fact]
    public async Task Category_must_exist_and_be_active()
    {
        var client = await ClientAsync();
        var admin = await ClientAsync(Roles.Admin);
        var inactive = await CreateCategoryAsync(client);
        await admin.PostAsync($"{CategoryUrl}/{inactive.Id}/deactivate", null);

        var missing = await client.PostAsJsonAsync(Url, NewItem(categoryId: Guid.NewGuid()), TestJson.Options);
        var deactivated = await client.PostAsJsonAsync(Url, NewItem(categoryId: inactive.Id), TestJson.Options);

        Assert.Contains("categoryId", await ErrorFieldsAsync(missing));
        Assert.Contains("categoryId", await ErrorFieldsAsync(deactivated));
    }

    // ---------------------------------------------------------------- cost price (Admin only)

    [Fact]
    public async Task Cost_price_is_hidden_from_staff_and_visible_to_admin()
    {
        var admin = await ClientAsync(Roles.Admin);
        var staff = await ClientAsync(Roles.Staff);
        var item = await CreateAsync(admin, NewItem(cost: 800m));

        var asAdmin = await admin.GetFromJsonAsync<ItemResponse>($"{Url}/{item.Id}", TestJson.Options);
        var asStaff = await staff.GetFromJsonAsync<ItemResponse>($"{Url}/{item.Id}", TestJson.Options);
        var staffList = await staff.GetFromJsonAsync<PagedResult<ItemListItem>>($"{Url}?search={item.Code}", TestJson.Options);
        var adminList = await admin.GetFromJsonAsync<PagedResult<ItemListItem>>($"{Url}?search={item.Code}", TestJson.Options);

        Assert.Equal(800m, asAdmin!.CostPrice);
        Assert.Null(asStaff!.CostPrice);
        Assert.Null(Assert.Single(staffList!.Items).CostPrice);
        Assert.Equal(800m, Assert.Single(adminList!.Items).CostPrice);
        // The raw response must not carry the number: the costPrice property is null (or not sent at all).
        // (Do not search the whole text for "800": the random item name or an id can contain those digits.)
        var raw = await staff.GetStringAsync($"{Url}/{item.Id}");
        using var json = JsonDocument.Parse(raw);
        if (json.RootElement.TryGetProperty("costPrice", out var cost))
        {
            Assert.Equal(JsonValueKind.Null, cost.ValueKind);
        }
    }

    [Fact]
    public async Task Staff_cannot_set_a_cost_price()
    {
        var staff = await ClientAsync(Roles.Staff);
        var item = await CreateAsync(staff);

        var create = await staff.PostAsJsonAsync(Url, NewItem(cost: 500m), TestJson.Options);
        var update = await staff.PutAsJsonAsync($"{Url}/{item.Id}", UpdateFrom(item, cost: 500m), TestJson.Options);

        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);
    }

    [Fact]
    public async Task A_staff_edit_leaves_the_cost_price_unchanged()
    {
        var admin = await ClientAsync(Roles.Admin);
        var staff = await ClientAsync(Roles.Staff);
        var item = await CreateAsync(admin, NewItem(cost: 700m));
        var staffView = await staff.GetFromJsonAsync<ItemResponse>($"{Url}/{item.Id}", TestJson.Options);

        var response = await staff.PutAsJsonAsync($"{Url}/{item.Id}", UpdateFrom(staffView!, price: 1500m), TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var adminView = await admin.GetFromJsonAsync<ItemResponse>($"{Url}/{item.Id}", TestJson.Options);
        Assert.Equal(1500m, adminView!.SellingPrice);
        Assert.Equal(700m, adminView.CostPrice);
    }

    // ---------------------------------------------------------------- update

    [Fact]
    public async Task Update_changes_details_but_not_the_code_or_stock_and_is_audited()
    {
        var client = await ClientAsync();
        var item = await CreateAsync(client, NewItem(openingStock: 4m));

        var response = await client.PutAsJsonAsync($"{Url}/{item.Id}",
            UpdateFrom(item, name: "Renamed Sofa", price: 1250.75m), TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await ReadAsync<ItemResponse>(response);
        Assert.Equal(item.Code, updated.Code);
        Assert.Equal("Renamed Sofa", updated.Name);
        Assert.Equal(1250.75m, updated.SellingPrice);
        Assert.Equal(4m, updated.CurrentStock);
        Assert.NotNull(updated.UpdatedAtUtc);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var log = await db.AuditLogs.SingleAsync(a => a.Action == "Item.Updated" && a.EntityId == item.Id.ToString());
            Assert.Contains("₹1,000.00 → ₹1,250.75", log.Details);
            Assert.NotNull(log.UserId);
        }
    }

    [Fact]
    public async Task Stock_cannot_be_set_through_the_update_endpoint()
    {
        var client = await ClientAsync();
        var item = await CreateAsync(client, NewItem(openingStock: 4m));

        // Extra fields in the body are ignored: stock only changes through stock movements.
        var response = await client.PutAsJsonAsync($"{Url}/{item.Id}", new
        {
            name = item.Name, unit = item.Unit, sellingPrice = item.SellingPrice,
            rowVersion = item.RowVersion, currentStock = 9999, tracksStock = false, code = "HACKED"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reloaded = await client.GetFromJsonAsync<ItemResponse>($"{Url}/{item.Id}", TestJson.Options);
        Assert.Equal(4m, reloaded!.CurrentStock);
        Assert.True(reloaded.TracksStock);
        Assert.Equal(item.Code, reloaded.Code);
    }

    [Fact]
    public async Task Update_with_an_old_row_version_is_rejected_so_changes_are_not_lost()
    {
        var client = await ClientAsync();
        var item = await CreateAsync(client);

        var first = await client.PutAsJsonAsync($"{Url}/{item.Id}", UpdateFrom(item, name: "First Editor"), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.PutAsJsonAsync($"{Url}/{item.Id}", UpdateFrom(item, name: "Second Editor"), TestJson.Options);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("First Editor", (await client.GetFromJsonAsync<ItemResponse>($"{Url}/{item.Id}", TestJson.Options))!.Name);
    }

    [Fact]
    public async Task Update_without_a_row_version_is_rejected()
    {
        var client = await ClientAsync();
        var item = await CreateAsync(client);

        var response = await client.PutAsJsonAsync($"{Url}/{item.Id}",
            new { name = "No Version", unit = "pcs", sellingPrice = 10 });

        Assert.Contains("rowVersion", await ErrorFieldsAsync(response));
    }

    // ---------------------------------------------------------------- deactivate / delete

    [Fact]
    public async Task Only_an_admin_can_deactivate_and_the_item_keeps_its_history()
    {
        var admin = await ClientAsync(Roles.Admin);
        var staff = await ClientAsync(Roles.Staff);
        var item = await CreateAsync(admin, NewItem(openingStock: 3m));

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsync($"{Url}/{item.Id}/deactivate", null)).StatusCode);

        var deactivate = await admin.PostAsync($"{Url}/{item.Id}/deactivate", null);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.False((await ReadAsync<ItemResponse>(deactivate)).IsActive);

        var active = await admin.GetFromJsonAsync<PagedResult<ItemListItem>>($"{Url}?search={item.Code}", TestJson.Options);
        Assert.Empty(active!.Items);
        var inactive = await admin.GetFromJsonAsync<PagedResult<ItemListItem>>($"{Url}?search={item.Code}&status=Inactive", TestJson.Options);
        Assert.Single(inactive!.Items);

        var history = await admin.GetFromJsonAsync<StockHistoryResponse>($"{Url}/{item.Id}/stock/movements", TestJson.Options);
        Assert.Single(history!.Movements.Items);

        var activate = await admin.PostAsync($"{Url}/{item.Id}/activate", null);
        Assert.True((await ReadAsync<ItemResponse>(activate)).IsActive);
    }

    [Fact]
    public async Task Items_cannot_be_deleted_through_the_api()
    {
        var admin = await ClientAsync(Roles.Admin);
        var item = await CreateAsync(admin);

        var response = await admin.DeleteAsync($"{Url}/{item.Id}");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Url}/{item.Id}")).StatusCode);
    }

    // ---------------------------------------------------------------- list / search

    [Fact]
    public async Task Search_filters_sorting_and_paging_work()
    {
        var staff = await ClientAsync();
        var category = await CreateCategoryAsync(staff);
        var token = "Zx" + Guid.NewGuid().ToString("N")[..8];
        var cheap = await CreateAsync(staff, NewItem(name: $"A {token}", price: 100m, categoryId: category.Id, openingStock: 5m));
        var pricey = await CreateAsync(staff, NewItem(name: $"B {token}", price: 900m, categoryId: category.Id));
        var middle = await CreateAsync(staff, NewItem(name: $"C {token}", price: 500m, categoryId: category.Id, openingStock: 2m));

        async Task<PagedResult<ItemListItem>> ListAsync(string query) =>
            (await staff.GetFromJsonAsync<PagedResult<ItemListItem>>($"{Url}?search={token}{query}", TestJson.Options))!;

        Assert.Equal([pricey.Id, middle.Id, cheap.Id], (await ListAsync("&sortBy=Price&sortDirection=Desc")).Items.Select(i => i.Id));
        Assert.Equal([cheap.Id, middle.Id], (await ListAsync("&stock=InStock&sortBy=Name")).Items.Select(i => i.Id));
        Assert.Equal([pricey.Id], (await ListAsync("&stock=OutOfStock")).Items.Select(i => i.Id));
        Assert.Equal(3, (await ListAsync($"&categoryId={category.Id}")).TotalCount);
        Assert.Equal(category.Name, (await ListAsync("")).Items[0].CategoryName);

        var page2 = await ListAsync("&sortBy=Name&page=2&pageSize=2");
        Assert.Equal(3, page2.TotalCount);
        Assert.Equal(2, page2.TotalPages);
        Assert.Equal([middle.Id], page2.Items.Select(i => i.Id));

        // Search also matches the category name and is case-insensitive.
        var byCategory = await staff.GetFromJsonAsync<PagedResult<ItemListItem>>(
            $"{Url}?search={category.Name.ToUpperInvariant()}", TestJson.Options);
        Assert.Equal(3, byCategory!.TotalCount);
    }

    [Fact]
    public async Task Search_treats_wildcard_characters_as_plain_text()
    {
        var client = await ClientAsync();
        await CreateAsync(client);

        var result = await client.GetFromJsonAsync<PagedResult<ItemListItem>>(
            $"{Url}?search={Uri.EscapeDataString("%")}&status=All", TestJson.Options);

        Assert.DoesNotContain(result!.Items, i => !i.Name.Contains('%') && !i.Code.Contains('%'));
    }

    [Theory]
    [InlineData("?pageSize=500")]
    [InlineData("?pageSize=0")]
    [InlineData("?page=0")]
    [InlineData("?sortBy=Bogus")]
    [InlineData("?stock=Maybe")]
    [InlineData("?categoryId=not-a-guid")]
    public async Task Invalid_list_parameters_are_rejected(string queryString)
    {
        var client = await ClientAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Url + queryString)).StatusCode);
    }

    [Fact]
    public async Task Unknown_item_returns_404()
    {
        var client = await ClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }

    [Theory]
    [InlineData("GET", Url)]
    [InlineData("POST", Url)]
    [InlineData("GET", CategoryUrl)]
    [InlineData("POST", CategoryUrl)]
    [InlineData("POST", Url + "/00000000-0000-0000-0000-000000000001/stock/receive")]
    public async Task Anonymous_users_cannot_access_items(string method, string url)
    {
        var response = await factory.CreateBrowserClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? JsonContent.Create(new { }) : null
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---------------------------------------------------------------- categories

    [Fact]
    public async Task Category_names_are_unique_ignoring_capital_letters()
    {
        var staff = await ClientAsync();
        var name = UniqueName("Cat");
        await CreateCategoryAsync(staff, name);

        var duplicate = await staff.PostAsJsonAsync(CategoryUrl, new CreateCategoryRequest(name.ToUpperInvariant()));
        var concurrent = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            staff.PostAsJsonAsync(CategoryUrl, new CreateCategoryRequest(UniqueName("Same") + "X"))));

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.All(concurrent, r => Assert.True(r.StatusCode is HttpStatusCode.Created));
    }

    [Fact]
    public async Task Simultaneous_creates_of_the_same_category_name_save_only_one()
    {
        var staff = await ClientAsync();
        var name = UniqueName("Race");

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            staff.PostAsJsonAsync(CategoryUrl, new CreateCategoryRequest(name))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
    }

    [Theory]
    [InlineData("")]
    [InlineData("X")]
    [InlineData("Bad\u0001Name")]
    public async Task Invalid_category_names_are_rejected(string name)
    {
        var staff = await ClientAsync();

        var response = await staff.PostAsJsonAsync(CategoryUrl, new CreateCategoryRequest(name));

        Assert.Contains("name", await ErrorFieldsAsync(response));
    }

    [Fact]
    public async Task Only_an_admin_can_rename_or_deactivate_categories_and_counts_are_shown()
    {
        var staff = await ClientAsync(Roles.Staff);
        var admin = await ClientAsync(Roles.Admin);
        var category = await CreateCategoryAsync(staff);
        await CreateAsync(staff, NewItem(categoryId: category.Id));

        Assert.Equal(HttpStatusCode.Forbidden,
            (await staff.PutAsJsonAsync($"{CategoryUrl}/{category.Id}", new UpdateCategoryRequest("Nope"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsync($"{CategoryUrl}/{category.Id}/deactivate", null)).StatusCode);

        var newName = UniqueName("Renamed");
        var rename = await admin.PutAsJsonAsync($"{CategoryUrl}/{category.Id}", new UpdateCategoryRequest(newName));
        Assert.Equal(newName, (await ReadAsync<CategoryResponse>(rename)).Name);

        var deactivate = await admin.PostAsync($"{CategoryUrl}/{category.Id}/deactivate", null);
        var result = await ReadAsync<CategoryResponse>(deactivate);
        Assert.False(result.IsActive);
        Assert.Equal(1, result.ItemCount);

        var activeList = await staff.GetFromJsonAsync<List<CategoryResponse>>(CategoryUrl, TestJson.Options);
        Assert.DoesNotContain(activeList!, c => c.Id == category.Id);
        var allList = await staff.GetFromJsonAsync<List<CategoryResponse>>($"{CategoryUrl}?status=All", TestJson.Options);
        Assert.Contains(allList!, c => c.Id == category.Id);
    }
}
