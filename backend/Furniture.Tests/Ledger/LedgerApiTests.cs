using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Ledger;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Infrastructure.Services;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Furniture.Tests.Ledger;

/// <summary>
/// Phase 4 acceptance checks through the real API and a real SQL Server test database:
/// - opening ₹1,000 + charge ₹500 − receipt ₹300 = ₹1,200 due
/// - a receipt larger than the due amount shows as an advance (when policy allows)
/// - running balances stay correct across dates
/// - reversals restore the correct balance
/// - ledger entries cannot be edited or deleted
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class LedgerApiTests(ApiFactory factory)
{
    private static readonly DateOnly Today = BusinessDate.Today(TimeProvider.System);

    // ---------------------------------------------------------------- helpers

    private async Task<HttpClient> ClientAsync(string role = Roles.Admin) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static async Task<CustomerResponse> CreateCustomerAsync(HttpClient client, OpeningBalanceRequest? opening = null)
    {
        var phone = "9" + Random.Shared.NextInt64(100_000_000, 999_999_999);
        var response = await client.PostAsJsonAsync("/api/v1/customers",
            new CreateCustomerRequest("Ledger Customer " + Guid.NewGuid().ToString("N")[..6], phone, null, null, null, opening),
            TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerResponse>(TestJson.Options))!;
    }

    private static OpeningBalanceRequest Due(decimal amount, DateOnly date) => new(amount, OpeningBalanceType.Due, date, null);

    /// <summary>Stands in for a sale (Phase 6) or payment (Phase 7), which have no API yet.</summary>
    private async Task<Guid> InsertEntryAsync(Guid customerId, DateOnly date, LedgerEntryType type,
        decimal debit = 0, decimal credit = 0, string? reference = null)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var entry = new LedgerEntry
            {
                CustomerId = customerId, EntryDate = date, EntryType = type,
                Debit = debit, Credit = credit, Description = $"Test {type}", ReferenceNumber = reference
            };
            db.LedgerEntries.Add(entry);
            await db.SaveChangesAsync();
            return entry.Id;
        }
    }

    private static async Task<CustomerLedgerResponse> GetLedgerAsync(HttpClient client, Guid customerId, string query = "")
    {
        var response = await client.GetAsync($"/api/v1/customers/{customerId}/ledger{query}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerLedgerResponse>(TestJson.Options))!;
    }

    private static Task<HttpResponseMessage> AdjustAsync(HttpClient client, Guid customerId, AdjustmentRequest request) =>
        client.PostAsJsonAsync($"/api/v1/customers/{customerId}/ledger/adjustments", request, TestJson.Options);

    private static Task<HttpResponseMessage> ReverseAsync(HttpClient client, Guid customerId, Guid entryId,
        string reason = "Entered by mistake", DateOnly? date = null) =>
        client.PostAsJsonAsync($"/api/v1/customers/{customerId}/ledger/{entryId}/reverse",
            new ReverseEntryRequest(reason, date), TestJson.Options);

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestJson.Options))!;

    // ---------------------------------------------------------------- acceptance: balances

    [Fact]
    public async Task Opening_1000_plus_charge_500_minus_receipt_300_shows_1200_due()
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client, Due(1000m, Today.AddDays(-10)));
        await InsertEntryAsync(customer.Id, Today.AddDays(-5), LedgerEntryType.Sale, debit: 500m, reference: "INV-T1");
        await InsertEntryAsync(customer.Id, Today.AddDays(-1), LedgerEntryType.Payment, credit: 300m, reference: "RCPT-T1");

        var ledger = await GetLedgerAsync(client, customer.Id);

        Assert.Equal([1000m, 1500m, 1200m], ledger.Entries.Items.Select(e => e.Balance));
        Assert.Equal(new CustomerBalanceSummary(1500m, 300m, 1200m, BalanceStatus.Due), ledger.Summary);
        Assert.Equal(1200m, ledger.Period.ClosingBalance);
        Assert.Equal(BalanceStatus.Due, ledger.Period.ClosingStatus);

        var balance = await client.GetFromJsonAsync<CustomerBalanceResponse>(
            $"/api/v1/customers/{customer.Id}/balance", TestJson.Options);
        Assert.Equal(1200m, balance!.Summary.Balance);

        // Customer list uses the SAME rule.
        var list = await client.GetFromJsonAsync<PagedResult<CustomerListItem>>(
            $"/api/v1/customers?search={customer.Code}", TestJson.Options);
        var row = Assert.Single(list!.Items);
        Assert.Equal((1500m, 300m, 1200m), (row.TotalCharged, row.TotalReceived, row.Balance));
    }

    [Fact]
    public async Task Running_balance_is_correct_when_entries_are_recorded_out_of_date_order()
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client);
        // Recorded in this order: latest date first.
        await InsertEntryAsync(customer.Id, Today, LedgerEntryType.Payment, credit: 100m);
        await InsertEntryAsync(customer.Id, Today.AddDays(-20), LedgerEntryType.Sale, debit: 700m);
        await InsertEntryAsync(customer.Id, Today.AddDays(-10), LedgerEntryType.Sale, debit: 50m);

        var ledger = await GetLedgerAsync(client, customer.Id);

        Assert.Equal([Today.AddDays(-20), Today.AddDays(-10), Today], ledger.Entries.Items.Select(e => e.EntryDate));
        Assert.Equal([700m, 750m, 650m], ledger.Entries.Items.Select(e => e.Balance));
    }

    [Fact]
    public async Task Receipt_larger_than_due_is_shown_as_advance()
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client, Due(500m, Today.AddDays(-3)));
        await InsertEntryAsync(customer.Id, Today, LedgerEntryType.Payment, credit: 800m);

        var ledger = await GetLedgerAsync(client, customer.Id);

        var last = ledger.Entries.Items[^1];
        Assert.Equal(-300m, last.Balance);
        Assert.Equal(BalanceStatus.Advance, last.BalanceStatus);
        Assert.Equal(BalanceStatus.Advance, ledger.Summary.Status);
        Assert.Equal(-300m, ledger.Summary.Balance);
    }

    [Fact]
    public async Task Advance_payment_policy_is_enforced_when_switched_off()
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client, Due(500m, Today));

        using var scope = factory.Services.CreateScope();
        var poster = scope.ServiceProvider.GetRequiredService<LedgerPoster>();

        // Policy ON (default): an ₹800 receipt against ₹500 due is allowed (₹300 advance).
        await poster.EnsureReceiptAllowedAsync(customer.Id, 800m, default);

        await SetAdvancePaymentsAsync(false);
        try
        {
            var error = await Assert.ThrowsAsync<BusinessRuleException>(
                () => poster.EnsureReceiptAllowedAsync(customer.Id, 800m, default));
            Assert.Contains("₹500.00", error.Message);
            await poster.EnsureReceiptAllowedAsync(customer.Id, 500m, default); // exact amount is fine
        }
        finally
        {
            await SetAdvancePaymentsAsync(true);
        }
    }

    private async Task SetAdvancePaymentsAsync(bool allowed)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var settings = await db.BusinessSettings.SingleAsync();
            settings.AllowAdvancePayments = allowed;
            await db.SaveChangesAsync();
        }
    }

    // ---------------------------------------------------------------- filters and paging

    [Fact]
    public async Task Date_filter_shows_brought_forward_period_totals_and_closing_balance()
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client, Due(1000m, Today.AddDays(-30)));
        await InsertEntryAsync(customer.Id, Today.AddDays(-20), LedgerEntryType.Sale, debit: 400m);
        await InsertEntryAsync(customer.Id, Today.AddDays(-10), LedgerEntryType.Payment, credit: 600m);
        await InsertEntryAsync(customer.Id, Today.AddDays(-2), LedgerEntryType.Sale, debit: 90m);

        var from = Today.AddDays(-25);
        var to = Today.AddDays(-5);
        var ledger = await GetLedgerAsync(client, customer.Id, $"?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

        Assert.Equal(1000m, ledger.Period.BroughtForward);          // opening, before 'from'
        Assert.Equal(2, ledger.Entries.TotalCount);                   // sale + payment inside the dates
        Assert.Equal(400m, ledger.Period.TotalDebit);
        Assert.Equal(600m, ledger.Period.TotalCredit);
        Assert.Equal(800m, ledger.Period.ClosingBalance);             // 1000 + 400 − 600
        Assert.Equal([1400m, 800m], ledger.Entries.Items.Select(e => e.Balance));
        Assert.Equal(890m, ledger.Summary.Balance);                   // whole account is unaffected by the filter
    }

    [Fact]
    public async Task Type_filter_hides_rows_but_keeps_the_true_running_balance()
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client, Due(1000m, Today.AddDays(-5)));
        await InsertEntryAsync(customer.Id, Today.AddDays(-4), LedgerEntryType.Sale, debit: 500m);
        await InsertEntryAsync(customer.Id, Today.AddDays(-3), LedgerEntryType.Payment, credit: 300m);

        var ledger = await GetLedgerAsync(client, customer.Id, "?types=Payment");

        var payment = Assert.Single(ledger.Entries.Items);
        Assert.Equal(LedgerEntryType.Payment, payment.EntryType);
        Assert.Equal(1200m, payment.Balance);
        Assert.Equal(300m, ledger.Period.TotalCredit);
        Assert.Equal(0m, ledger.Period.TotalDebit);
    }

    [Fact]
    public async Task Ledger_is_paged()
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client);
        for (var i = 0; i < 5; i++)
        {
            await InsertEntryAsync(customer.Id, Today.AddDays(-10 + i), LedgerEntryType.Sale, debit: 10m);
        }

        var page2 = await GetLedgerAsync(client, customer.Id, "?page=2&pageSize=2");

        Assert.Equal(5, page2.Entries.TotalCount);
        Assert.Equal(3, page2.Entries.TotalPages);
        Assert.Equal([30m, 40m], page2.Entries.Items.Select(e => e.Balance)); // running balance continues across pages
    }

    [Theory]
    [InlineData("?from=2026-05-10&to=2026-05-01")]
    [InlineData("?pageSize=1000")]
    [InlineData("?types=Bogus")]
    public async Task Invalid_ledger_filters_are_rejected(string query)
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client);

        var response = await client.GetAsync($"/api/v1/customers/{customer.Id}/ledger{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Ledger_of_unknown_customer_is_404()
    {
        var client = await ClientAsync(Roles.Staff);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/customers/{Guid.NewGuid()}/ledger")).StatusCode);
    }

    // ---------------------------------------------------------------- adjustments

    [Fact]
    public async Task Admin_adjustment_changes_the_balance_gets_a_reference_and_is_audited()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin, Due(1000m, Today.AddDays(-2)));

        var increase = await AdjustAsync(admin, customer.Id,
            new AdjustmentRequest(AdjustmentDirection.IncreaseDue, 250m, Today, "Delivery charge was missed"));
        Assert.Equal(HttpStatusCode.Created, increase.StatusCode);
        var added = await ReadAsync<LedgerEntryResponse>(increase);
        Assert.Matches(@"^ADJ-\d{6}$", added.ReferenceNumber!);
        Assert.Equal(250m, added.Debit);
        Assert.Equal(1250m, added.Balance);
        Assert.Equal("Delivery charge was missed", added.Reason);
        Assert.False(string.IsNullOrEmpty(added.CreatedBy));

        var decrease = await AdjustAsync(admin, customer.Id,
            new AdjustmentRequest(AdjustmentDirection.DecreaseDue, 100.50m, Today, "Discount given for scratch"));
        Assert.Equal(1149.50m, (await ReadAsync<LedgerEntryResponse>(decrease)).Balance);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(2, await db.AuditLogs.CountAsync(a =>
                a.Action == "Ledger.AdjustmentAdded" && a.EntityId == customer.Id.ToString()));
        }
    }

    [Fact]
    public async Task Staff_cannot_add_adjustments_or_reverse_entries()
    {
        var staff = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(staff, Due(100m, Today));

        var adjust = await AdjustAsync(staff, customer.Id,
            new AdjustmentRequest(AdjustmentDirection.DecreaseDue, 10m, Today, "Trying as staff"));
        var reverse = await ReverseAsync(staff, customer.Id, customer.OpeningBalance!.LedgerEntryId);

        Assert.Equal(HttpStatusCode.Forbidden, adjust.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reverse.StatusCode);
    }

    [Theory]
    [InlineData(null, 100, "Valid reason", "direction")]
    [InlineData(AdjustmentDirection.IncreaseDue, 0, "Valid reason", "amount")]
    [InlineData(AdjustmentDirection.IncreaseDue, -5, "Valid reason", "amount")]
    [InlineData(AdjustmentDirection.IncreaseDue, 10.555, "Valid reason", "amount")]
    [InlineData(AdjustmentDirection.IncreaseDue, 100, "", "reason")]
    [InlineData(AdjustmentDirection.IncreaseDue, 100, "abc", "reason")]   // too short to explain anything
    public async Task Invalid_adjustments_are_rejected(AdjustmentDirection? direction, decimal amount, string reason, string field)
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin);

        var response = await AdjustAsync(admin, customer.Id, new AdjustmentRequest(direction, amount, Today, reason));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains(field, problem!.Errors.Keys);
    }

    [Fact]
    public async Task Adjustment_cannot_be_dated_in_the_future()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin);

        var response = await AdjustAsync(admin, customer.Id,
            new AdjustmentRequest(AdjustmentDirection.IncreaseDue, 10m, Today.AddDays(1), "Future dated"));

        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("entryDate", problem!.Errors.Keys);
    }

    // ---------------------------------------------------------------- reversals

    [Fact]
    public async Task Reversing_the_opening_balance_restores_the_balance_and_keeps_history()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin, Due(1000m, Today.AddDays(-7)));
        await InsertEntryAsync(customer.Id, Today.AddDays(-3), LedgerEntryType.Sale, debit: 500m);
        var openingId = customer.OpeningBalance!.LedgerEntryId;

        var response = await ReverseAsync(admin, customer.Id, openingId, "Opening balance was wrong");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var reversal = await ReadAsync<LedgerEntryResponse>(response);
        Assert.Equal(1000m, reversal.Credit);
        Assert.Equal(LedgerEntryType.Adjustment, reversal.EntryType);
        Assert.Equal(openingId, reversal.ReversesEntryId);
        Assert.Equal(500m, reversal.Balance);

        var ledger = await GetLedgerAsync(admin, customer.Id);
        Assert.Equal(3, ledger.Entries.TotalCount);                 // original still there
        var original = ledger.Entries.Items.Single(e => e.Id == openingId);
        Assert.Equal(reversal.Id, original.ReversedByEntryId);
        Assert.False(original.CanReverse);
        Assert.Equal(new CustomerBalanceSummary(500m, 0m, 500m, BalanceStatus.Due), ledger.Summary); // pair left out of totals

        var details = await admin.GetFromJsonAsync<CustomerResponse>($"/api/v1/customers/{customer.Id}", TestJson.Options);
        Assert.True(details!.OpeningBalance!.IsReversed);
        Assert.Equal(500m, details.Balance.Balance);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var log = await db.AuditLogs.SingleAsync(a => a.Action == "Ledger.EntryReversed" && a.EntityId == customer.Id.ToString());
            Assert.Contains("Opening balance was wrong", log.Details);
        }
    }

    [Fact]
    public async Task Reversing_an_adjustment_restores_the_previous_balance()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin, Due(300m, Today.AddDays(-1)));
        var adjustment = await ReadAsync<LedgerEntryResponse>(await AdjustAsync(admin, customer.Id,
            new AdjustmentRequest(AdjustmentDirection.IncreaseDue, 75.25m, Today, "Wrong extra charge")));
        Assert.Equal(375.25m, adjustment.Balance);

        var reversal = await ReadAsync<LedgerEntryResponse>(await ReverseAsync(admin, customer.Id, adjustment.Id));

        Assert.Equal(300m, reversal.Balance);
        Assert.Equal(adjustment.ReferenceNumber, reversal.ReferenceNumber);
    }

    [Fact]
    public async Task An_entry_can_be_reversed_only_once_even_with_simultaneous_requests()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin, Due(1000m, Today));
        var openingId = customer.OpeningBalance!.LedgerEntryId;

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => ReverseAsync(admin, customer.Id, openingId)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created),
            r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        var ledger = await GetLedgerAsync(admin, customer.Id);
        Assert.Equal(0m, ledger.Summary.Balance);
    }

    [Fact]
    public async Task A_reversal_entry_cannot_be_reversed()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin, Due(1000m, Today));
        var reversal = await ReadAsync<LedgerEntryResponse>(
            await ReverseAsync(admin, customer.Id, customer.OpeningBalance!.LedgerEntryId));

        var response = await ReverseAsync(admin, customer.Id, reversal.Id);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(LedgerEntryType.Sale)]
    [InlineData(LedgerEntryType.Payment)]
    public async Task Sales_and_payments_are_not_reversed_from_the_ledger(LedgerEntryType type)
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin);
        var entryId = await InsertEntryAsync(customer.Id, Today, type,
            debit: type == LedgerEntryType.Sale ? 100m : 0m, credit: type == LedgerEntryType.Payment ? 100m : 0m);

        var response = await ReverseAsync(admin, customer.Id, entryId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var ledger = await GetLedgerAsync(admin, customer.Id);
        Assert.Equal(1, ledger.Entries.TotalCount);
    }

    [Fact]
    public async Task Reversal_needs_a_reason_and_cannot_be_dated_before_the_original()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin, Due(100m, Today.AddDays(-2)));
        var openingId = customer.OpeningBalance!.LedgerEntryId;

        var noReason = await ReverseAsync(admin, customer.Id, openingId, reason: "  ");
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        var tooEarly = await ReverseAsync(admin, customer.Id, openingId, date: Today.AddDays(-5));
        var problem = await tooEarly.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("reversalDate", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Entry_of_another_customer_cannot_be_reversed()
    {
        var admin = await ClientAsync();
        var owner = await CreateCustomerAsync(admin, Due(100m, Today));
        var other = await CreateCustomerAsync(admin);

        var response = await ReverseAsync(admin, other.Id, owner.OpeningBalance!.LedgerEntryId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------------------------------------------------------------- immutability

    [Fact]
    public async Task Ledger_entries_cannot_be_edited_or_deleted_through_the_api()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin, Due(100m, Today));
        var entryUrl = $"/api/v1/customers/{customer.Id}/ledger/{customer.OpeningBalance!.LedgerEntryId}";

        var put = await admin.PutAsJsonAsync(entryUrl, new { debit = 1 });
        var delete = await admin.DeleteAsync(entryUrl);

        Assert.False(put.IsSuccessStatusCode);
        Assert.False(delete.IsSuccessStatusCode);
        var ledger = await GetLedgerAsync(admin, customer.Id);
        Assert.Equal(100m, Assert.Single(ledger.Entries.Items).Debit);
    }

    [Fact]
    public async Task Inactive_customers_khata_cannot_be_changed()
    {
        var admin = await ClientAsync();
        var customer = await CreateCustomerAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/v1/customers/{customer.Id}/deactivate", null)).StatusCode);

        var response = await AdjustAsync(admin, customer.Id,
            new AdjustmentRequest(AdjustmentDirection.IncreaseDue, 10m, Today, "Should be blocked"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Anonymous_users_cannot_read_the_ledger()
    {
        var response = await factory.CreateBrowserClient().GetAsync($"/api/v1/customers/{Guid.NewGuid()}/ledger");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Balance_as_of_a_past_date_ignores_later_entries()
    {
        var client = await ClientAsync(Roles.Staff);
        var customer = await CreateCustomerAsync(client, Due(1000m, Today.AddDays(-10)));
        await InsertEntryAsync(customer.Id, Today.AddDays(-1), LedgerEntryType.Payment, credit: 400m);

        var past = await client.GetFromJsonAsync<CustomerBalanceResponse>(
            $"/api/v1/customers/{customer.Id}/balance?asOf={Today.AddDays(-5):yyyy-MM-dd}", TestJson.Options);

        Assert.Equal(1000m, past!.Summary.Balance);
    }
}
