using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Settings;
using Furniture.Application.Validators;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Quotations;

/// <summary>
/// Quotations through the real API and SQL Server: the server calculates exactly the numbers of the
/// business's own quotation, editing replaces the lines, nothing touches the khata or stock, and the
/// business details printed on top can only be changed by an Admin.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class QuotationApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/quotations";
    private const string SettingsUrl = "/api/v1/settings/business";

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestJson.Options))!;

    private static async Task<IReadOnlyList<string>> ErrorKeysAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys.ToList();
    }

    /// <summary>The four lines of the OM INTERIOR quotation for EUREKA LAB.</summary>
    private static SaveQuotationRequest EurekaLab(string? toName = null) => new(
        null, toName ?? "EUREKA LAB " + Guid.NewGuid().ToString("N")[..6], "Unjha Branch", null,
        [
            new("Working Table", 154m, 30m, 24m, 1, 850m),
            new("Working Table", 154m, 30m, 48m, 1, 850m),
            new("Storage", 84m, 84m, 18m, 1, 850m),
            new("Glass Division", 14.5m, 39m, null, 8, 300m)
        ],
        null);

    [Fact]
    public async Task Server_calculates_the_same_numbers_as_the_business_quotation()
    {
        var client = await ClientAsync();
        var response = await client.PostAsJsonAsync(Url, EurekaLab(), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var q = await ReadAsync<QuotationResponse>(response);

        Assert.StartsWith("QT-", q.QuotationNumber);
        Assert.Equal(new[] { 64.17m, 128.33m, 73.50m, 31.42m }, q.Lines.Select(l => l.SqFt));
        Assert.Equal(new[] { 54_545m, 109_081m, 62_475m, 9_426m }, q.Lines.Select(l => l.Amount));
        Assert.Equal(235_527m, q.GrandTotal);
        Assert.Null(q.Lines[3].DepthInch);
        Assert.Equal("Unjha Branch", q.ToAddress);
        Assert.Equal(QuotationRules.DefaultTerms, q.Terms); // empty terms → the standard condition
        Assert.NotNull(q.CreatedBy);

        var fetched = await client.GetFromJsonAsync<QuotationResponse>($"{Url}/{q.Id}", TestJson.Options);
        Assert.Equal(235_527m, fetched!.GrandTotal);
    }

    [Fact]
    public async Task Quotation_numbers_are_unique_and_in_order()
    {
        var client = await ClientAsync();
        var first = await ReadAsync<QuotationResponse>(await client.PostAsJsonAsync(Url, EurekaLab(), TestJson.Options));
        var second = await ReadAsync<QuotationResponse>(await client.PostAsJsonAsync(Url, EurekaLab(), TestJson.Options));
        Assert.True(string.CompareOrdinal(second.QuotationNumber, first.QuotationNumber) > 0);
    }

    [Fact]
    public async Task Editing_replaces_lines_recalculates_and_keeps_the_number()
    {
        var client = await ClientAsync();
        var created = await ReadAsync<QuotationResponse>(await client.PostAsJsonAsync(Url, EurekaLab(), TestJson.Options));

        var edit = new SaveQuotationRequest(created.QuotationDate, "EUREKA LAB", "Unjha Branch\nMehsana", "98984 17939",
            [new("Wardrobe", 72m, 24m, 84m, 2, 900m)], "Final billing as per actual measurement on site.\n50% advance.");
        var response = await client.PutAsJsonAsync($"{Url}/{created.Id}", edit, TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await ReadAsync<QuotationResponse>(response);

        Assert.Equal(created.QuotationNumber, updated.QuotationNumber);
        var line = Assert.Single(updated.Lines);
        Assert.Equal(1, line.LineNumber);
        Assert.Equal(168.00m, line.SqFt);          // 72 × 24 × 84 ÷ 1728 × 2
        Assert.Equal(151_200m, line.Amount);
        Assert.Equal(151_200m, updated.GrandTotal);
        Assert.Equal("9898417939", updated.ToPhone);
        Assert.Equal("Unjha Branch\nMehsana", updated.ToAddress);
        Assert.NotNull(updated.UpdatedAtUtc);

        // The old lines are really gone from the database (not orphaned).
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(1, await db.QuotationLines.CountAsync(l => l.QuotationId == created.Id));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "Quotation.Updated" && a.EntityId == created.Id.ToString()));
        }
    }

    [Fact]
    public async Task Totals_sent_by_the_browser_cannot_exist_and_quotations_do_not_touch_khata_or_stock()
    {
        var client = await ClientAsync();
        int ledgerBefore, stockBefore;
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            ledgerBefore = await db.LedgerEntries.CountAsync();
            stockBefore = await db.StockMovements.CountAsync();
        }

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(Url, EurekaLab(), TestJson.Options)).StatusCode);

        (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(ledgerBefore, await db.LedgerEntries.CountAsync());
            Assert.Equal(stockBefore, await db.StockMovements.CountAsync());
        }
    }

    [Fact]
    public async Task Invalid_lines_are_rejected_and_nothing_is_saved()
    {
        var client = await ClientAsync();
        var bad = new SaveQuotationRequest(null, " ", null, "12345", [
            new("", 0m, 30m, null, 1, 850m),
            new("Table", 10m, 10m, -1m, 0, -5m),
            new("Shelf", 10.123m, 10m, null, 1, 1.001m)
        ], null);

        var keys = await ErrorKeysAsync(await client.PostAsJsonAsync(Url, bad, TestJson.Options));
        Assert.Contains("ToName", keys, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("ToPhone", keys, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(keys, k => k.Equals("Lines[0].Description", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, k => k.Equals("Lines[0].LengthInch", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, k => k.Equals("Lines[1].depthInch", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, k => k.Equals("Lines[1].Nangs", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, k => k.Equals("Lines[1].Rate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, k => k.Equals("Lines[2].LengthInch", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, k => k.Equals("Lines[2].Rate", StringComparison.OrdinalIgnoreCase));

        var empty = new SaveQuotationRequest(null, "Party", null, null, [], null);
        Assert.Contains("Lines", await ErrorKeysAsync(await client.PostAsJsonAsync(Url, empty, TestJson.Options)),
            StringComparer.OrdinalIgnoreCase);

        var future = EurekaLab() with { QuotationDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)) };
        Assert.Contains("QuotationDate", await ErrorKeysAsync(await client.PostAsJsonAsync(Url, future, TestJson.Options)),
            StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task List_searches_by_party_name_and_unknown_quotation_is_404()
    {
        var client = await ClientAsync();
        var name = "Search Party " + Guid.NewGuid().ToString("N")[..8];
        var created = await ReadAsync<QuotationResponse>(await client.PostAsJsonAsync(Url, EurekaLab(name), TestJson.Options));

        var page = await client.GetFromJsonAsync<PagedResult<QuotationListItem>>($"{Url}?search={Uri.EscapeDataString(name)}", TestJson.Options);
        var item = Assert.Single(page!.Items);
        Assert.Equal(created.Id, item.Id);
        Assert.Equal(4, item.LineCount);
        Assert.Equal(235_527m, item.GrandTotal);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PutAsJsonAsync($"{Url}/{Guid.NewGuid()}", EurekaLab(), TestJson.Options)).StatusCode);
    }

    [Fact]
    public async Task Quotations_require_login_and_there_is_no_delete()
    {
        var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(Url, EurekaLab(), TestJson.Options)).StatusCode);

        var client = await ClientAsync();
        var created = await ReadAsync<QuotationResponse>(await client.PostAsJsonAsync(Url, EurekaLab(), TestJson.Options));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await client.DeleteAsync($"{Url}/{created.Id}")).StatusCode);
    }

    // ---------------------------------------------------------------- business details

    [Fact]
    public async Task Admin_sets_business_details_staff_can_read_but_not_change()
    {
        var admin = await ClientAsync(Roles.Admin);
        var staff = await ClientAsync();
        var request = new UpdateBusinessProfileRequest("OM INTERIOR", "Pinkal Mewada", "Furniture & Interior Works",
            "+91 98984 17939", null, "Unjha", "24abcde1234f1z5");

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PutAsJsonAsync(SettingsUrl, request, TestJson.Options)).StatusCode);

        var response = await admin.PutAsJsonAsync(SettingsUrl, request, TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var read = await staff.GetFromJsonAsync<BusinessProfileResponse>(SettingsUrl, TestJson.Options);
        Assert.Equal("OM INTERIOR", read!.BusinessName);
        Assert.Equal("Pinkal Mewada", read.OwnerName);
        Assert.Equal("Furniture & Interior Works", read.Tagline);
        Assert.Equal("9898417939", read.Phone);
        Assert.Equal("24ABCDE1234F1Z5", read.GstNumber);

        var bad = request with { BusinessName = "", Phone = "abc", GstNumber = "123" };
        var keys = await ErrorKeysAsync(await admin.PutAsJsonAsync(SettingsUrl, bad, TestJson.Options));
        Assert.Contains("BusinessName", keys, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Phone", keys, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("GstNumber", keys, StringComparer.OrdinalIgnoreCase);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "Settings.BusinessProfileUpdated"));
        }
    }
}
