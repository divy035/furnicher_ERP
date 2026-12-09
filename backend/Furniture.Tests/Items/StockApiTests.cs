using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Items;
using Furniture.Domain.Enums;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Items;

/// <summary>
/// Phase 5 acceptance checks (stock): stock changes only through movements, never goes below zero
/// (unless allowed), keeps 3 decimals, and always equals the sum of its movements — even with
/// many people changing it at the same time.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class StockApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/items";

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static async Task<ItemResponse> CreateItemAsync(HttpClient client, decimal openingStock = 0m, bool tracksStock = true)
    {
        var request = new CreateItemRequest("S" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
            "Stock Test " + Guid.NewGuid().ToString("N")[..6], null, null, tracksStock ? "pcs" : "trip", 1000m, null,
            tracksStock, openingStock);
        var response = await client.PostAsJsonAsync(Url, request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ItemResponse>(TestJson.Options))!;
    }

    private static Task<HttpResponseMessage> ReceiveAsync(HttpClient client, Guid itemId, decimal quantity, string? note = null) =>
        client.PostAsJsonAsync($"{Url}/{itemId}/stock/receive", new ReceiveStockRequest(quantity, null, note), TestJson.Options);

    private static Task<HttpResponseMessage> AdjustAsync(HttpClient client, Guid itemId,
        StockAdjustmentDirection? direction, decimal quantity, string reason = "Counted the godown stock again") =>
        client.PostAsJsonAsync($"{Url}/{itemId}/stock/adjust",
            new AdjustStockRequest(direction, quantity, null, reason), TestJson.Options);

    private static async Task<decimal> StockOfAsync(HttpClient client, Guid itemId) =>
        (await client.GetFromJsonAsync<ItemResponse>($"{Url}/{itemId}", TestJson.Options))!.CurrentStock;

    private async Task SetAllowNegativeStockAsync(bool value)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            await db.BusinessSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.AllowNegativeStock, value));
        }
    }

    private async Task AssertStockEqualsMovementsAsync(Guid itemId)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var stock = await db.Items.AsNoTracking().Where(i => i.Id == itemId).Select(i => i.CurrentStock).SingleAsync();
            var sum = await db.StockMovements.Where(m => m.ItemId == itemId).SumAsync(m => (decimal?)m.Quantity) ?? 0m;
            Assert.Equal(sum, stock);
        }
    }

    // ---------------------------------------------------------------- receive

    [Fact]
    public async Task Staff_can_receive_stock_and_it_appears_in_the_history()
    {
        var staff = await ClientAsync(Roles.Staff);
        var item = await CreateItemAsync(staff, openingStock: 2m);

        var response = await ReceiveAsync(staff, item.Id, 10.5m, "  Delivery   bill 4521 ");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<StockChangeResponse>(TestJson.Options))!;
        Assert.Equal(StockMovementType.StockIn, result.MovementType);
        Assert.Equal(10.5m, result.QuantityChange);
        Assert.Equal(12.5m, result.CurrentStock);

        var history = (await staff.GetFromJsonAsync<StockHistoryResponse>($"{Url}/{item.Id}/stock/movements", TestJson.Options))!;
        Assert.Equal(12.5m, history.Item.CurrentStock);
        Assert.Equal([StockMovementType.OpeningStock, StockMovementType.StockIn], history.Movements.Items.Select(m => m.MovementType));
        Assert.Equal([2m, 12.5m], history.Movements.Items.Select(m => m.StockAfter));
        Assert.Contains("Delivery bill 4521", history.Movements.Items[1].Reason); // spaces cleaned up
        Assert.NotNull(history.Movements.Items[1].CreatedBy);
        await AssertStockEqualsMovementsAsync(item.Id);
    }

    [Fact]
    public async Task Stock_keeps_three_decimal_places_exactly()
    {
        var staff = await ClientAsync();
        var item = await CreateItemAsync(staff);

        await ReceiveAsync(staff, item.Id, 12.375m);
        await ReceiveAsync(staff, item.Id, 0.001m);

        Assert.Equal(12.376m, await StockOfAsync(staff, item.Id));
        await AssertStockEqualsMovementsAsync(item.Id);
    }

    [Theory]
    [InlineData(0, "quantity")]
    [InlineData(-3, "quantity")]
    [InlineData(1.2345, "quantity")]
    [InlineData(1000001, "quantity")]
    public async Task Invalid_receive_quantities_are_rejected(decimal quantity, string field)
    {
        var staff = await ClientAsync();
        var item = await CreateItemAsync(staff, openingStock: 5m);

        var response = await ReceiveAsync(staff, item.Id, quantity);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys;
        Assert.Contains(field, errors);
        Assert.Equal(5m, await StockOfAsync(staff, item.Id));
    }

    [Fact]
    public async Task Receive_rejects_a_future_date_and_a_long_note()
    {
        var staff = await ClientAsync();
        var item = await CreateItemAsync(staff);
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(3));

        var future = await staff.PostAsJsonAsync($"{Url}/{item.Id}/stock/receive",
            new ReceiveStockRequest(1m, tomorrow, null), TestJson.Options);
        var longNote = await ReceiveAsync(staff, item.Id, 1m, new string('x', 600));

        Assert.Equal(HttpStatusCode.BadRequest, future.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, longNote.StatusCode);
        Assert.Equal(0m, await StockOfAsync(staff, item.Id));
    }

    [Fact]
    public async Task Receiving_for_an_unknown_item_returns_404()
    {
        var staff = await ClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await ReceiveAsync(staff, Guid.NewGuid(), 1m)).StatusCode);
    }

    // ---------------------------------------------------------------- adjust

    [Fact]
    public async Task Only_an_admin_can_adjust_stock()
    {
        var staff = await ClientAsync(Roles.Staff);
        var item = await CreateItemAsync(staff, openingStock: 5m);

        var response = await AdjustAsync(staff, item.Id, StockAdjustmentDirection.Decrease, 1m);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(5m, await StockOfAsync(staff, item.Id));
    }

    [Fact]
    public async Task Admin_adjustment_changes_stock_with_a_reason_and_is_audited()
    {
        var admin = await ClientAsync(Roles.Admin);
        var item = await CreateItemAsync(admin, openingStock: 5m);

        var decrease = await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Decrease, 1.5m, "One piece damaged in godown");
        var increase = await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Increase, 4m, "Found 4 pieces at the old shop");

        Assert.Equal(HttpStatusCode.Created, decrease.StatusCode);
        var first = (await decrease.Content.ReadFromJsonAsync<StockChangeResponse>(TestJson.Options))!;
        Assert.Equal(StockMovementType.Adjustment, first.MovementType);
        Assert.Equal(-1.5m, first.QuantityChange);
        Assert.Equal(3.5m, first.CurrentStock);
        Assert.Equal(7.5m, (await increase.Content.ReadFromJsonAsync<StockChangeResponse>(TestJson.Options))!.CurrentStock);

        var history = (await admin.GetFromJsonAsync<StockHistoryResponse>($"{Url}/{item.Id}/stock/movements", TestJson.Options))!;
        Assert.Equal([5m, 3.5m, 7.5m], history.Movements.Items.Select(m => m.StockAfter));
        Assert.Equal("One piece damaged in godown", history.Movements.Items[1].Reason);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(2, await db.AuditLogs.CountAsync(a => a.Action == "Stock.Adjusted" && a.EntityId == item.Id.ToString()));
        }
        await AssertStockEqualsMovementsAsync(item.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ok")]
    [InlineData("....")]
    public async Task Adjustment_needs_a_meaningful_reason(string reason)
    {
        var admin = await ClientAsync(Roles.Admin);
        var item = await CreateItemAsync(admin, openingStock: 5m);

        var response = await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Decrease, 1m, reason);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("reason", (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys);
        Assert.Equal(5m, await StockOfAsync(admin, item.Id));
    }

    [Fact]
    public async Task Adjustment_needs_a_direction_and_a_positive_quantity()
    {
        var admin = await ClientAsync(Roles.Admin);
        var item = await CreateItemAsync(admin, openingStock: 5m);

        var noDirection = await AdjustAsync(admin, item.Id, null, 1m);
        var zero = await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Increase, 0m);
        var negative = await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Increase, -2m);

        Assert.Contains("direction", (await noDirection.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys);
        Assert.Equal(HttpStatusCode.BadRequest, zero.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal(5m, await StockOfAsync(admin, item.Id));
    }

    // ---------------------------------------------------------------- never below zero

    [Fact]
    public async Task Stock_cannot_go_below_zero_while_negative_stock_is_off()
    {
        await SetAllowNegativeStockAsync(false);
        var admin = await ClientAsync(Roles.Admin);
        var item = await CreateItemAsync(admin, openingStock: 3m);

        var tooMuch = await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Decrease, 3.001m);
        var exact = await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Decrease, 3m);

        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        var problem = await tooMuch.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("Not enough stock", problem!.Detail);
        Assert.Equal(HttpStatusCode.Created, exact.StatusCode);
        Assert.Equal(0m, await StockOfAsync(admin, item.Id));
        await AssertStockEqualsMovementsAsync(item.Id);
    }

    [Fact]
    public async Task Stock_may_go_below_zero_only_when_the_setting_allows_it()
    {
        var admin = await ClientAsync(Roles.Admin);
        var item = await CreateItemAsync(admin, openingStock: 1m);
        await SetAllowNegativeStockAsync(true);
        try
        {
            var response = await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Decrease, 3m);

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            Assert.Equal(-2m, await StockOfAsync(admin, item.Id));
            await AssertStockEqualsMovementsAsync(item.Id);
        }
        finally
        {
            await SetAllowNegativeStockAsync(false);
        }
    }

    [Fact]
    public async Task Many_simultaneous_decreases_never_take_stock_below_zero()
    {
        await SetAllowNegativeStockAsync(false);
        var admin = await ClientAsync(Roles.Admin);
        var item = await CreateItemAsync(admin, openingStock: 5m);

        // 12 people each try to remove 1 piece, but only 5 exist.
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ =>
            AdjustAsync(admin, item.Id, StockAdjustmentDirection.Decrease, 1m)));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
        Assert.Equal(0m, await StockOfAsync(admin, item.Id));
        await AssertStockEqualsMovementsAsync(item.Id);
    }

    [Fact]
    public async Task Simultaneous_receipts_are_all_counted()
    {
        var staff = await ClientAsync();
        var item = await CreateItemAsync(staff);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ReceiveAsync(staff, item.Id, 2.5m)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        Assert.Equal(25m, await StockOfAsync(staff, item.Id));
        await AssertStockEqualsMovementsAsync(item.Id);
    }

    // ---------------------------------------------------------------- services & history

    [Fact]
    public async Task A_service_item_cannot_be_adjusted_either()
    {
        var admin = await ClientAsync(Roles.Admin);
        var service = await CreateItemAsync(admin, tracksStock: false);

        var response = await AdjustAsync(admin, service.Id, StockAdjustmentDirection.Increase, 1m);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0m, await StockOfAsync(admin, service.Id));
    }

    [Fact]
    public async Task The_database_itself_refuses_stock_on_a_service()
    {
        var admin = await ClientAsync(Roles.Admin);
        var service = await CreateItemAsync(admin, tracksStock: false);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE [Items] SET [CurrentStock] = 5 WHERE [Id] = {service.Id}"));
        }
    }

    [Fact]
    public async Task History_can_be_filtered_by_type_and_paged()
    {
        var admin = await ClientAsync(Roles.Admin);
        var item = await CreateItemAsync(admin, openingStock: 10m);
        await ReceiveAsync(admin, item.Id, 1m);
        await ReceiveAsync(admin, item.Id, 2m);
        await AdjustAsync(admin, item.Id, StockAdjustmentDirection.Decrease, 1m);

        var onlyIn = (await admin.GetFromJsonAsync<StockHistoryResponse>(
            $"{Url}/{item.Id}/stock/movements?types=StockIn", TestJson.Options))!;
        var page = (await admin.GetFromJsonAsync<StockHistoryResponse>(
            $"{Url}/{item.Id}/stock/movements?page=2&pageSize=3", TestJson.Options))!;

        Assert.Equal(2, onlyIn.Movements.TotalCount);
        Assert.All(onlyIn.Movements.Items, m => Assert.Equal(StockMovementType.StockIn, m.MovementType));
        Assert.Equal([11m, 13m], onlyIn.Movements.Items.Select(m => m.StockAfter)); // running stock stays correct when filtered
        Assert.Equal(4, page.Movements.TotalCount);
        Assert.Equal([12m], page.Movements.Items.Select(m => m.StockAfter));
    }

    [Theory]
    [InlineData("?pageSize=501")]
    [InlineData("?page=0")]
    [InlineData("?types=Bogus")]
    [InlineData("?from=2026-12-31&to=2026-01-01")]
    public async Task Invalid_history_filters_are_rejected(string queryString)
    {
        var staff = await ClientAsync();
        var item = await CreateItemAsync(staff);

        var response = await staff.GetAsync($"{Url}/{item.Id}/stock/movements{queryString}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Stock_movements_cannot_be_edited_or_deleted_in_the_database()
    {
        var staff = await ClientAsync();
        var item = await CreateItemAsync(staff, openingStock: 4m);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var movement = await db.StockMovements.FirstAsync(m => m.ItemId == item.Id);
            movement.Quantity = 999m;
            await Assert.ThrowsAnyAsync<Exception>(() => db.SaveChangesAsync());
        }

        var (scope2, db2) = factory.CreateDbContext();
        using (scope2)
        {
            var movement = await db2.StockMovements.FirstAsync(m => m.ItemId == item.Id);
            db2.StockMovements.Remove(movement);
            await Assert.ThrowsAnyAsync<Exception>(() => db2.SaveChangesAsync());
        }
        await AssertStockEqualsMovementsAsync(item.Id);
    }
}
