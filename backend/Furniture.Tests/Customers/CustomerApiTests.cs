using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Customers;

/// <summary>
/// Phase 3 acceptance checks, through the real HTTP API and a real SQL Server test database:
/// - duplicate/invalid data is handled safely
/// - customer code is unique under concurrent requests
/// - deactivated customers remain in historical transactions
/// - opening balance appears in the ledger and is auditable
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed partial class CustomerApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/customers";
    private static readonly DateOnly Today = BusinessDate.Today(TimeProvider.System);

    // ---------------------------------------------------------------- helpers

    private static string UniquePhone() => "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);
    // Letters only: a search term with 3+ digits is treated as a phone number, which made this flaky.
    private static string UniqueToken() =>
        "Zq" + new string(Guid.NewGuid().ToString("N")[..8].Select(c => (char)('g' + (c % 16) % 10)).ToArray());

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static CreateCustomerRequest NewCustomer(string? name = null, string? phone = null,
        OpeningBalanceRequest? opening = null, bool allowDuplicatePhone = false) =>
        new(name ?? "Test Customer " + UniqueToken(), phone ?? UniquePhone(), null, null, null, opening, allowDuplicatePhone);

    private static Task<HttpResponseMessage> PostCustomerAsync(HttpClient client, CreateCustomerRequest request) =>
        client.PostAsJsonAsync(Url, request, TestJson.Options);

    private static async Task<CustomerResponse> CreateAsync(HttpClient client, CreateCustomerRequest? request = null)
    {
        var response = await PostCustomerAsync(client, request ?? NewCustomer());
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerResponse>(TestJson.Options))!;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestJson.Options))!;

    private static async Task<IReadOnlyCollection<string>> ErrorFieldsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        return problem!.Errors.Keys.ToList();
    }

    [GeneratedRegex(@"^C-\d{5}$")]
    private static partial Regex CustomerCodePattern();

    // ---------------------------------------------------------------- create

    [Fact]
    public async Task Create_generates_a_code_and_cleans_up_the_input()
    {
        var client = await ClientAsync();
        var digits = UniquePhone();
        var spacedPhone = $"+91 {digits[..5]} {digits[5..]}";

        var created = await CreateAsync(client,
            new CreateCustomerRequest("  Ramesh    Kumar  ", spacedPhone, " ramesh@example.com ",
                "Shop 4,\r\nMain Road", null, null));

        Assert.Matches(CustomerCodePattern(), created.Code);
        Assert.Equal("Ramesh Kumar", created.Name);
        Assert.Equal(digits, created.Phone);                // stored as 10 digits
        Assert.Equal("ramesh@example.com", created.Email);
        Assert.Equal("Shop 4,\nMain Road", created.Address);
        Assert.True(created.IsActive);
        Assert.Null(created.OpeningBalance);
        Assert.Equal(new CustomerBalanceSummary(0m, 0m, 0m, BalanceStatus.Settled), created.Balance);
        Assert.False(string.IsNullOrEmpty(created.RowVersion));
    }

    [Fact]
    public async Task Client_cannot_choose_the_customer_code_or_balance()
    {
        var client = await ClientAsync();
        var body = new
        {
            code = "C-99999",
            name = "Sneaky Code",
            phone = UniquePhone(),
            balance = 5000,
            isActive = false
        };

        var response = await client.PostAsJsonAsync(Url, body);

        var created = await ReadAsync<CustomerResponse>(response);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotEqual("C-99999", created.Code);
        Assert.Equal(0m, created.Balance.Balance);
        Assert.True(created.IsActive);
    }

    [Fact]
    public async Task Customer_codes_are_unique_under_concurrent_requests()
    {
        var client = await ClientAsync();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 25).Select(_ => PostCustomerAsync(client, NewCustomer())));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Created, r.StatusCode));
        var codes = (await Task.WhenAll(responses.Select(ReadAsync<CustomerResponse>))).Select(c => c.Code).ToList();
        Assert.All(codes, c => Assert.Matches(CustomerCodePattern(), c));
        Assert.Equal(codes.Count, codes.Distinct().Count());

        // No gaps either: 25 concurrent saves used 25 consecutive numbers.
        var numbers = codes.Select(c => int.Parse(c[2..])).Order().ToList();
        Assert.Equal(Enumerable.Range(numbers[0], 25), numbers);
    }

    [Theory]
    [InlineData("", "9876543210", "name")]
    [InlineData("   ", "9876543210", "name")]
    [InlineData("A", "9876543210", "name")]           // too short
    [InlineData("12345", "9876543210", "name")]       // no letters
    [InlineData("Bad\u0001Name", "9876543210", "name")]
    [InlineData("Valid Name", "", "phone")]
    [InlineData("Valid Name", "12345", "phone")]
    [InlineData("Valid Name", "98765abcde", "phone")]
    public async Task Invalid_customer_fields_are_rejected(string name, string phone, string field)
    {
        var client = await ClientAsync();

        var response = await PostCustomerAsync(client, new CreateCustomerRequest(name, phone, null, null, null, null));

        Assert.Contains(field, await ErrorFieldsAsync(response));
    }

    [Fact]
    public async Task Invalid_email_and_overlong_fields_are_rejected()
    {
        var client = await ClientAsync();
        var request = new CreateCustomerRequest("Valid Name", UniquePhone(), "not-an-email",
            new string('a', 501), new string('n', 1001), null);

        var fields = await ErrorFieldsAsync(await PostCustomerAsync(client, request));

        Assert.Contains("email", fields);
        Assert.Contains("address", fields);
        Assert.Contains("notes", fields);
    }

    [Fact]
    public async Task Duplicate_phone_is_rejected_unless_explicitly_allowed()
    {
        var client = await ClientAsync();
        var phone = UniquePhone();
        var first = await CreateAsync(client, NewCustomer(phone: phone));

        // Same number typed differently is still recognised as the same phone.
        var duplicate = await PostCustomerAsync(client, NewCustomer(phone: "+91 " + phone));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        var problem = await duplicate.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains(first.Code, problem!.Detail);
        // A machine-readable code lets the screen offer "save anyway" without reading the message text.
        Assert.Equal("duplicate_phone", problem.Extensions["code"]?.ToString());

        var allowed = await PostCustomerAsync(client, NewCustomer(phone: phone, allowDuplicatePhone: true));
        Assert.Equal(HttpStatusCode.Created, allowed.StatusCode);
    }

    [Fact]
    public async Task Failed_validation_saves_nothing_and_uses_no_code()
    {
        var client = await ClientAsync();
        var before = await CreateAsync(client);

        var bad = await PostCustomerAsync(client, NewCustomer(opening: new OpeningBalanceRequest(-5m, OpeningBalanceType.Due, Today, null)));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var after = await CreateAsync(client);
        Assert.Equal(int.Parse(before.Code[2..]) + 1, int.Parse(after.Code[2..]));
    }

    // ---------------------------------------------------------------- opening balance

    [Fact]
    public async Task Opening_balance_due_is_a_dated_debit_ledger_entry_and_is_audited()
    {
        var client = await ClientAsync();
        var asOf = Today.AddDays(-30);

        var created = await CreateAsync(client, NewCustomer(
            opening: new OpeningBalanceRequest(1000m, OpeningBalanceType.Due, asOf, "Old khata book page 12")));

        // API response
        Assert.Equal(new CustomerBalanceSummary(1000m, 0m, 1000m, BalanceStatus.Due), created.Balance);
        Assert.NotNull(created.OpeningBalance);
        Assert.Equal(OpeningBalanceType.Due, created.OpeningBalance!.Type);
        Assert.Equal(1000m, created.OpeningBalance.Amount);
        Assert.Equal(asOf, created.OpeningBalance.AsOfDate);
        Assert.Equal("OB-" + created.Code, created.OpeningBalance.ReferenceNumber);

        // Ledger (source of truth) and audit trail in the database
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var entry = await db.LedgerEntries.SingleAsync(e => e.CustomerId == created.Id);
            Assert.Equal(LedgerEntryType.OpeningBalance, entry.EntryType);
            Assert.Equal(1000m, entry.Debit);
            Assert.Equal(0m, entry.Credit);
            Assert.Equal(asOf, entry.EntryDate);
            Assert.Contains("Old khata book page 12", entry.Description);
            Assert.NotNull(entry.CreatedByUserId);

            var actions = await db.AuditLogs
                .Where(a => a.EntityType == "Customer" && a.EntityId == created.Id.ToString())
                .Select(a => new { a.Action, a.UserId })
                .ToListAsync();
            Assert.Contains(actions, a => a.Action == "Customer.Created" && a.UserId == entry.CreatedByUserId);
            Assert.Contains(actions, a => a.Action == "Customer.OpeningBalanceRecorded" && a.UserId == entry.CreatedByUserId);
        }
    }

    [Fact]
    public async Task Opening_balance_advance_is_a_credit_and_shows_as_advance()
    {
        var client = await ClientAsync();

        var created = await CreateAsync(client, NewCustomer(
            opening: new OpeningBalanceRequest(250.50m, OpeningBalanceType.Advance, Today, null)));

        Assert.Equal(new CustomerBalanceSummary(0m, 250.50m, -250.50m, BalanceStatus.Advance), created.Balance);
        Assert.Equal(OpeningBalanceType.Advance, created.OpeningBalance!.Type);
    }

    [Fact]
    public async Task Opening_balance_can_be_added_later_but_only_once()
    {
        var client = await ClientAsync();
        var customer = await CreateAsync(client);
        var url = $"{Url}/{customer.Id}/opening-balance";

        var first = await client.PostAsJsonAsync(url,
            new OpeningBalanceRequest(500m, OpeningBalanceType.Due, Today, null), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(500m, (await ReadAsync<CustomerResponse>(first)).Balance.Balance);

        var second = await client.PostAsJsonAsync(url,
            new OpeningBalanceRequest(900m, OpeningBalanceType.Due, Today, null), TestJson.Options);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        var reloaded = await client.GetFromJsonAsync<CustomerResponse>($"{Url}/{customer.Id}", TestJson.Options);
        Assert.Equal(500m, reloaded!.Balance.Balance);
    }

    [Fact]
    public async Task Concurrent_opening_balances_for_one_customer_save_only_one()
    {
        var client = await ClientAsync();
        var customer = await CreateAsync(client);
        var url = $"{Url}/{customer.Id}/opening-balance";

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            client.PostAsJsonAsync(url, new OpeningBalanceRequest(100m, OpeningBalanceType.Due, Today, null), TestJson.Options)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(1, await db.LedgerEntries.CountAsync(e => e.CustomerId == customer.Id));
        }
    }

    [Theory]
    [InlineData(0, "amount")]
    [InlineData(-100, "amount")]
    [InlineData(10.555, "amount")]           // more than 2 decimals
    [InlineData(1000000000, "amount")]       // over the ₹99,99,99,999.99 limit
    public async Task Invalid_opening_balance_amounts_are_rejected(decimal amount, string field)
    {
        var client = await ClientAsync();
        var customer = await CreateAsync(client);

        var response = await client.PostAsJsonAsync($"{Url}/{customer.Id}/opening-balance",
            new OpeningBalanceRequest(amount, OpeningBalanceType.Due, Today, null), TestJson.Options);

        Assert.Contains(field, await ErrorFieldsAsync(response));
    }

    [Fact]
    public async Task Opening_balance_needs_a_type_and_a_date_that_is_not_in_the_future()
    {
        var client = await ClientAsync();
        var customer = await CreateAsync(client);
        var url = $"{Url}/{customer.Id}/opening-balance";

        var noType = await client.PostAsJsonAsync(url, new { amount = 100, asOfDate = Today });
        Assert.Contains("type", await ErrorFieldsAsync(noType));

        var noDate = await client.PostAsJsonAsync(url, new { amount = 100, type = "Due" });
        Assert.Contains("asOfDate", await ErrorFieldsAsync(noDate));

        var future = await client.PostAsJsonAsync(url,
            new OpeningBalanceRequest(100m, OpeningBalanceType.Due, Today.AddDays(1), null), TestJson.Options);
        Assert.Contains("asOfDate", await ErrorFieldsAsync(future));
    }

    [Fact]
    public async Task Opening_balance_cannot_be_dated_after_the_first_transaction()
    {
        var client = await ClientAsync();
        var customer = await CreateAsync(client);
        await AddLedgerEntryAsync(customer.Id, Today.AddDays(-10), debit: 300m);

        var tooLate = await client.PostAsJsonAsync($"{Url}/{customer.Id}/opening-balance",
            new OpeningBalanceRequest(100m, OpeningBalanceType.Due, Today.AddDays(-5), null), TestJson.Options);
        Assert.Contains("asOfDate", await ErrorFieldsAsync(tooLate));

        var ok = await client.PostAsJsonAsync($"{Url}/{customer.Id}/opening-balance",
            new OpeningBalanceRequest(100m, OpeningBalanceType.Due, Today.AddDays(-10), null), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    // ---------------------------------------------------------------- update

    [Fact]
    public async Task Update_changes_details_but_never_the_code_and_is_audited()
    {
        var client = await ClientAsync();
        var customer = await CreateAsync(client);
        var newPhone = UniquePhone();

        var response = await client.PutAsJsonAsync($"{Url}/{customer.Id}",
            new UpdateCustomerRequest("Renamed Customer", newPhone, "new@example.com", "New address", "VIP", customer.RowVersion),
            TestJson.Options);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await ReadAsync<CustomerResponse>(response);
        Assert.Equal(customer.Code, updated.Code);
        Assert.Equal("Renamed Customer", updated.Name);
        Assert.Equal(newPhone, updated.Phone);
        Assert.NotNull(updated.UpdatedAtUtc);
        Assert.NotEqual(customer.RowVersion, updated.RowVersion);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var log = await db.AuditLogs.SingleAsync(a => a.Action == "Customer.Updated" && a.EntityId == customer.Id.ToString());
            Assert.Contains("Renamed Customer", log.Details);
            Assert.NotNull(log.UserId);
        }
    }

    [Fact]
    public async Task Update_with_an_old_row_version_is_rejected_so_changes_are_not_lost()
    {
        var client = await ClientAsync();
        var customer = await CreateAsync(client);

        var first = await client.PutAsJsonAsync($"{Url}/{customer.Id}",
            new UpdateCustomerRequest("First Editor", customer.Phone, null, null, null, customer.RowVersion), TestJson.Options);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        // Second person still has the old rowVersion.
        var second = await client.PutAsJsonAsync($"{Url}/{customer.Id}",
            new UpdateCustomerRequest("Second Editor", customer.Phone, null, null, null, customer.RowVersion), TestJson.Options);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var conflict = await second.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("stale_data", conflict!.Extensions["code"]?.ToString());

        var reloaded = await client.GetFromJsonAsync<CustomerResponse>($"{Url}/{customer.Id}", TestJson.Options);
        Assert.Equal("First Editor", reloaded!.Name);
    }

    [Fact]
    public async Task Update_without_row_version_is_rejected()
    {
        var client = await ClientAsync();
        var customer = await CreateAsync(client);

        var response = await client.PutAsJsonAsync($"{Url}/{customer.Id}",
            new { name = "No Version", phone = customer.Phone });

        Assert.Contains("rowVersion", await ErrorFieldsAsync(response));
    }

    [Fact]
    public async Task Update_to_another_customers_phone_is_rejected()
    {
        var client = await ClientAsync();
        var a = await CreateAsync(client);
        var b = await CreateAsync(client);

        var response = await client.PutAsJsonAsync($"{Url}/{b.Id}",
            new UpdateCustomerRequest(b.Name, a.Phone, null, null, null, b.RowVersion), TestJson.Options);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal("duplicate_phone", problem!.Extensions["code"]?.ToString());
    }

    // ---------------------------------------------------------------- deactivate / activate

    [Fact]
    public async Task Staff_cannot_deactivate_or_activate_customers()
    {
        var staff = await ClientAsync(Roles.Staff);
        var customer = await CreateAsync(staff);

        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsync($"{Url}/{customer.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await staff.PostAsync($"{Url}/{customer.Id}/activate", null)).StatusCode);
    }

    [Fact]
    public async Task Customer_with_a_balance_cannot_be_deactivated()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateAsync(admin, NewCustomer(
            opening: new OpeningBalanceRequest(750m, OpeningBalanceType.Due, Today, null)));

        var response = await admin.PostAsync($"{Url}/{customer.Id}/deactivate", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Contains("₹750.00", problem!.Detail);
    }

    [Fact]
    public async Task Deactivated_customer_keeps_its_history_and_can_be_activated_again()
    {
        var admin = await ClientAsync(Roles.Admin);
        var token = UniqueToken();
        var customer = await CreateAsync(admin, NewCustomer(name: "History " + token,
            opening: new OpeningBalanceRequest(500m, OpeningBalanceType.Due, Today.AddDays(-3), null)));
        // Simulates the customer paying it off (payments arrive in Phase 7) → balance ₹0.
        await AddLedgerEntryAsync(customer.Id, Today, credit: 500m);

        var deactivate = await admin.PostAsync($"{Url}/{customer.Id}/deactivate", null);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);
        Assert.False((await ReadAsync<CustomerResponse>(deactivate)).IsActive);

        // Hidden from the default (active) list, visible under Inactive.
        var active = await admin.GetFromJsonAsync<PagedResult<CustomerListItem>>($"{Url}?search={token}", TestJson.Options);
        Assert.Empty(active!.Items);
        var inactive = await admin.GetFromJsonAsync<PagedResult<CustomerListItem>>($"{Url}?search={token}&status=Inactive", TestJson.Options);
        Assert.Single(inactive!.Items);

        // History is untouched: the customer and both ledger entries are still there.
        var details = await admin.GetFromJsonAsync<CustomerResponse>($"{Url}/{customer.Id}", TestJson.Options);
        Assert.Equal(new CustomerBalanceSummary(500m, 500m, 0m, BalanceStatus.Settled), details!.Balance);
        Assert.NotNull(details.OpeningBalance);
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(2, await db.LedgerEntries.CountAsync(e => e.CustomerId == customer.Id));
            Assert.True(await db.AuditLogs.AnyAsync(a => a.Action == "Customer.Deactivated" && a.EntityId == customer.Id.ToString()));
        }

        // No new opening balance on an inactive customer.
        var opening = await admin.PostAsJsonAsync($"{Url}/{customer.Id}/opening-balance",
            new OpeningBalanceRequest(1m, OpeningBalanceType.Due, Today, null), TestJson.Options);
        Assert.NotEqual(HttpStatusCode.Created, opening.StatusCode);

        var activate = await admin.PostAsync($"{Url}/{customer.Id}/activate", null);
        Assert.Equal(HttpStatusCode.OK, activate.StatusCode);
        Assert.True((await ReadAsync<CustomerResponse>(activate)).IsActive);
    }

    [Fact]
    public async Task Customers_cannot_be_deleted_through_the_api()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateAsync(admin);

        var response = await admin.DeleteAsync($"{Url}/{customer.Id}");

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"{Url}/{customer.Id}")).StatusCode);
    }

    // ---------------------------------------------------------------- list / search / paging

    [Fact]
    public async Task Search_finds_customers_by_name_phone_or_code()
    {
        var client = await ClientAsync();
        var token = UniqueToken();
        var phone = UniquePhone();
        var customer = await CreateAsync(client, NewCustomer(name: "Sharma Furniture " + token, phone: phone));

        async Task<IReadOnlyList<CustomerListItem>> SearchAsync(string term) =>
            (await client.GetFromJsonAsync<PagedResult<CustomerListItem>>(
                $"{Url}?search={Uri.EscapeDataString(term)}&pageSize=100", TestJson.Options))!.Items;

        Assert.Contains(await SearchAsync(token.ToUpperInvariant()), c => c.Id == customer.Id);   // case-insensitive
        Assert.Contains(await SearchAsync($"{phone[..5]} {phone[5..]}"), c => c.Id == customer.Id); // spaces ignored
        Assert.Contains(await SearchAsync(customer.Code), c => c.Id == customer.Id);
        Assert.DoesNotContain(await SearchAsync("NoSuchCustomer" + token), c => c.Id == customer.Id);
    }

    [Fact]
    public async Task Search_treats_wildcard_characters_as_plain_text()
    {
        var client = await ClientAsync();
        await CreateAsync(client);

        var result = await client.GetFromJsonAsync<PagedResult<CustomerListItem>>(
            $"{Url}?search={Uri.EscapeDataString("%")}&status=All", TestJson.Options);

        Assert.DoesNotContain(result!.Items, c => !c.Name.Contains('%'));
    }

    [Fact]
    public async Task List_shows_balances_and_supports_sorting_and_paging()
    {
        var client = await ClientAsync();
        var token = UniqueToken();
        var small = await CreateAsync(client, NewCustomer(name: $"A {token}",
            opening: new OpeningBalanceRequest(100m, OpeningBalanceType.Due, Today, null)));
        var large = await CreateAsync(client, NewCustomer(name: $"B {token}",
            opening: new OpeningBalanceRequest(9000m, OpeningBalanceType.Due, Today, null)));
        var advance = await CreateAsync(client, NewCustomer(name: $"C {token}",
            opening: new OpeningBalanceRequest(40m, OpeningBalanceType.Advance, Today, null)));

        var byBalance = await client.GetFromJsonAsync<PagedResult<CustomerListItem>>(
            $"{Url}?search={token}&sortBy=Balance&sortDirection=Desc", TestJson.Options);
        Assert.Equal([large.Id, small.Id, advance.Id], byBalance!.Items.Select(c => c.Id));
        Assert.Equal(BalanceStatus.Due, byBalance.Items[0].BalanceStatus);
        Assert.Equal(9000m, byBalance.Items[0].TotalCharged);
        Assert.Equal(BalanceStatus.Advance, byBalance.Items[2].BalanceStatus);
        Assert.Equal(-40m, byBalance.Items[2].Balance);

        var page2 = await client.GetFromJsonAsync<PagedResult<CustomerListItem>>(
            $"{Url}?search={token}&sortBy=Name&page=2&pageSize=2", TestJson.Options);
        Assert.Equal(3, page2!.TotalCount);
        Assert.Equal(2, page2.TotalPages);
        Assert.Equal([advance.Id], page2.Items.Select(c => c.Id));
    }

    [Theory]
    [InlineData("?pageSize=500")]
    [InlineData("?pageSize=0")]
    [InlineData("?page=0")]
    [InlineData("?sortBy=Bogus")]
    [InlineData("?status=Deleted")]
    public async Task Invalid_list_parameters_are_rejected(string queryString)
    {
        var client = await ClientAsync();

        var response = await client.GetAsync(Url + queryString);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---------------------------------------------------------------- access

    [Theory]
    [InlineData("GET", Url)]
    [InlineData("POST", Url)]
    [InlineData("GET", Url + "/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", Url + "/00000000-0000-0000-0000-000000000001/opening-balance")]
    public async Task Anonymous_users_cannot_access_customers(string method, string url)
    {
        var response = await factory.CreateBrowserClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? JsonContent.Create(new { }) : null
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_customer_returns_404()
    {
        var client = await ClientAsync();

        var response = await client.GetAsync($"{Url}/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------------------------------------------------------------- data helpers

    /// <summary>
    /// Inserts a raw ledger entry directly, standing in for a sale (Phase 6) or payment (Phase 7)
    /// that does not have an API yet.
    /// </summary>
    private async Task AddLedgerEntryAsync(Guid customerId, DateOnly date, decimal debit = 0m, decimal credit = 0m)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            db.LedgerEntries.Add(new LedgerEntry
            {
                CustomerId = customerId,
                EntryDate = date,
                EntryType = debit > 0 ? LedgerEntryType.Adjustment : LedgerEntryType.Payment,
                Debit = debit,
                Credit = credit,
                Description = "Test entry",
                Reason = "Test"
            });
            await db.SaveChangesAsync();
        }
    }
}
