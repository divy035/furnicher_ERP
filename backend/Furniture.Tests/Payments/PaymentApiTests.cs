using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Items;
using Furniture.Application.DTOs.Ledger;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.DTOs.Sales;
using Furniture.Domain.Enums;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Tests.Payments;

/// <summary>
/// Phase 7 acceptance checks through the real API and SQL Server:
/// a payment lowers what the customer owes exactly once, part payments work, retries never record a
/// second payment, and a reversed payment restores the due amount while its history is kept.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class PaymentApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/payments";
    private const string CustomersUrl = "/api/v1/customers";

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));

    // ---------------------------------------------------------------- helpers

    private async Task<HttpClient> ClientAsync(string role = Roles.Staff) =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(role));

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestJson.Options))!;

    private static async Task<CustomerResponse> CreateCustomerAsync(HttpClient client, decimal openingDue = 0m)
    {
        var token = Guid.NewGuid().ToString("N")[..8];
        var opening = openingDue > 0 ? new OpeningBalanceRequest(openingDue, OpeningBalanceType.Due, Today.AddDays(-3), null) : null;
        var request = new CreateCustomerRequest("Pay Customer " + token, "9" + Random.Shared.NextInt64(100_000_000, 999_999_999),
            null, null, null, opening);
        var response = await client.PostAsJsonAsync(CustomersUrl, request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<CustomerResponse>(response);
    }

    private static CreatePaymentRequest NewPayment(Guid customerId, decimal amount, PaymentMode mode = PaymentMode.Cash,
        string? reference = null, DateOnly? date = null, Guid? key = null) =>
        new(customerId, amount, mode, date, reference, null, key);

    private static Task<HttpResponseMessage> PostPaymentAsync(HttpClient client, CreatePaymentRequest request) =>
        client.PostAsJsonAsync(Url, request, TestJson.Options);

    private static async Task<PaymentResponse> RecordAsync(HttpClient client, CreatePaymentRequest request)
    {
        var response = await PostPaymentAsync(client, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadAsync<PaymentResponse>(response);
    }

    private static Task<HttpResponseMessage> ReverseAsync(HttpClient client, Guid paymentId, string reason = "Cheque bounced at the bank") =>
        client.PostAsJsonAsync($"{Url}/{paymentId}/reverse", new ReversePaymentRequest(reason, null), TestJson.Options);

    private static async Task<CustomerBalanceSummary> BalanceAsync(HttpClient client, Guid customerId) =>
        (await client.GetFromJsonAsync<CustomerResponse>($"{CustomersUrl}/{customerId}", TestJson.Options))!.Balance;

    private static async Task<CustomerLedgerResponse> LedgerAsync(HttpClient client, Guid customerId) =>
        (await client.GetFromJsonAsync<CustomerLedgerResponse>($"{CustomersUrl}/{customerId}/ledger", TestJson.Options))!;

    private static async Task<IReadOnlyList<string>> ErrorKeysAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys.ToList();
    }

    private async Task SetAllowAdvanceAsync(bool value)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            await db.BusinessSettings.ExecuteUpdateAsync(s => s.SetProperty(x => x.AllowAdvancePayments, value));
        }
    }

    /// <summary>A sale to put dues on a customer's khata, through the real sales API.</summary>
    private static async Task<SaleResponse> SellAsync(HttpClient client, Guid customerId, decimal price, decimal quantity = 1m)
    {
        var itemRequest = new CreateItemRequest("P" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
            "Pay Item " + Guid.NewGuid().ToString("N")[..6], null, null, "pcs", price, null, true, quantity);
        var itemResponse = await client.PostAsJsonAsync("/api/v1/items", itemRequest, TestJson.Options);
        var item = await ReadAsync<ItemResponse>(itemResponse);
        var saleResponse = await client.PostAsJsonAsync("/api/v1/sales",
            new CreateSaleRequest(customerId, null, [new SaleLineRequest(item.Id, quantity, null, 0m)], null, null), TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, saleResponse.StatusCode);
        return await ReadAsync<SaleResponse>(saleResponse);
    }

    // ---------------------------------------------------------------- record

    [Fact]
    public async Task A_payment_credits_the_khata_once_and_gives_a_receipt()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 8000m);

        var payment = await RecordAsync(staff, new CreatePaymentRequest(
            customer.Id, 3000m, PaymentMode.Upi, null, "  UPI   4021 8873 ", "  Paid at the shop ", null));

        Assert.Matches(@"^RCPT-\d{6}$", payment.ReceiptNumber);
        Assert.Equal(PaymentStatus.Active, payment.Status);
        Assert.Equal(Today, payment.PaymentDate);
        Assert.Equal(3000m, payment.Amount);
        Assert.Equal(PaymentMode.Upi, payment.Mode);
        Assert.Equal("UPI 4021 8873", payment.ReferenceNumber);
        Assert.Equal("Paid at the shop", payment.Notes);
        Assert.Equal(customer.Id, payment.Customer.Id);
        Assert.NotNull(payment.CreatedBy);
        Assert.Equal(5000m, payment.CustomerBalance.Balance); // the receipt shows what is still due
        Assert.Equal(BalanceStatus.Due, payment.CustomerBalance.Status);

        var ledger = await LedgerAsync(staff, customer.Id);
        var entry = ledger.Entries.Items.Single(e => e.EntryType == LedgerEntryType.Payment);
        Assert.Equal(3000m, entry.Credit);
        Assert.Equal(0m, entry.Debit);
        Assert.Equal(payment.ReceiptNumber, entry.ReferenceNumber);
        Assert.Equal(5000m, entry.Balance);
        Assert.False(entry.CanReverse); // a payment is undone by reversing the payment
        Assert.Equal(payment.Id, entry.PaymentId); // the screen links the row to the receipt with this id
        Assert.Null(entry.SaleId);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "Payment.Recorded" && a.EntityId == payment.Id.ToString()));
        }
    }

    [Fact]
    public async Task The_khata_adds_up_opening_balance_sale_and_payment()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 1000m);
        await SellAsync(staff, customer.Id, price: 500m);

        await RecordAsync(staff, NewPayment(customer.Id, 300m));

        var balance = await BalanceAsync(staff, customer.Id);
        Assert.Equal(1200m, balance.Balance); // 1000 + 500 − 300
        Assert.Equal(1500m, balance.TotalCharged);
        Assert.Equal(300m, balance.TotalReceived);
        Assert.Equal(BalanceStatus.Due, balance.Status);
    }

    [Fact]
    public async Task Part_payments_bring_the_balance_to_settled()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 1000m);

        await RecordAsync(staff, NewPayment(customer.Id, 250.50m));
        Assert.Equal(749.50m, (await BalanceAsync(staff, customer.Id)).Balance);
        await RecordAsync(staff, NewPayment(customer.Id, 749.50m));

        var balance = await BalanceAsync(staff, customer.Id);
        Assert.Equal(0m, balance.Balance);
        Assert.Equal(BalanceStatus.Settled, balance.Status);
    }

    [Fact]
    public async Task A_backdated_payment_is_dated_correctly()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 500m);
        var date = Today.AddDays(-2);

        var payment = await RecordAsync(staff, NewPayment(customer.Id, 100m, date: date));

        Assert.Equal(date, payment.PaymentDate);
        var entry = (await LedgerAsync(staff, customer.Id)).Entries.Items.Single(e => e.EntryType == LedgerEntryType.Payment);
        Assert.Equal(date, entry.EntryDate);
    }

    [Fact]
    public async Task Receipt_numbers_are_in_sequence_and_unique()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff);

        var first = await RecordAsync(staff, NewPayment(customer.Id, 10m));
        var second = await RecordAsync(staff, NewPayment(customer.Id, 10m));

        Assert.Equal(long.Parse(first.ReceiptNumber[5..]) + 1, long.Parse(second.ReceiptNumber[5..]));
    }

    // ---------------------------------------------------------------- advance policy

    [Fact]
    public async Task A_payment_larger_than_the_due_becomes_an_advance_when_advances_are_allowed()
    {
        await SetAllowAdvanceAsync(true);
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 1000m);

        var payment = await RecordAsync(staff, NewPayment(customer.Id, 1500m));

        Assert.Equal(-500m, payment.CustomerBalance.Balance);
        Assert.Equal(BalanceStatus.Advance, payment.CustomerBalance.Status);
    }

    [Fact]
    public async Task A_payment_larger_than_the_due_is_rejected_when_advances_are_switched_off()
    {
        await SetAllowAdvanceAsync(false);
        try
        {
            var staff = await ClientAsync();
            var customer = await CreateCustomerAsync(staff, openingDue: 1000m);

            var tooMuch = await PostPaymentAsync(staff, NewPayment(customer.Id, 1000.01m));
            var exact = await PostPaymentAsync(staff, NewPayment(customer.Id, 1000m));

            Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
            Assert.Contains("Advance payments are switched off", (await tooMuch.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
            Assert.Equal(HttpStatusCode.Created, exact.StatusCode);
            Assert.Equal(0m, (await BalanceAsync(staff, customer.Id)).Balance);
        }
        finally
        {
            await SetAllowAdvanceAsync(true);
        }
    }

    [Fact]
    public async Task Simultaneous_payments_cannot_together_overpay_when_advances_are_switched_off()
    {
        await SetAllowAdvanceAsync(false);
        try
        {
            var staff = await ClientAsync();
            var customer = await CreateCustomerAsync(staff, openingDue: 1000m);

            // 6 receipts of ₹400 at once: only two fit inside ₹1,000.
            var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ =>
                PostPaymentAsync(staff, NewPayment(customer.Id, 400m))));

            Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
            Assert.Equal(200m, (await BalanceAsync(staff, customer.Id)).Balance);
        }
        finally
        {
            await SetAllowAdvanceAsync(true);
        }
    }

    // ---------------------------------------------------------------- validation

    [Fact]
    public async Task Invalid_payments_are_rejected_and_nothing_is_saved()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 1000m);

        Assert.Contains("amount", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(customer.Id, 0m))));
        Assert.Contains("amount", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(customer.Id, -5m))));
        Assert.Contains("amount", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(customer.Id, 10.555m))));
        Assert.Contains("amount", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(customer.Id, 1_000_000_000m))));
        Assert.Contains("mode", await ErrorKeysAsync(await PostPaymentAsync(staff, new CreatePaymentRequest(customer.Id, 10m, null, null, null, null, null))));
        Assert.Contains("customerId", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(Guid.Empty, 10m))));
        Assert.Contains("customerId", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(Guid.NewGuid(), 10m))));
        Assert.Contains("paymentDate", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(customer.Id, 10m, date: Today.AddDays(3)))));
        Assert.Contains("referenceNumber", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(customer.Id, 10m, PaymentMode.Cheque)))); // cheque number needed
        Assert.Contains("referenceNumber", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(customer.Id, 10m, PaymentMode.Upi, new string('x', 101)))));
        Assert.Contains("referenceNumber", await ErrorKeysAsync(await PostPaymentAsync(staff, NewPayment(customer.Id, 10m, PaymentMode.Upi, "bad\u0001ref"))));
        Assert.Contains("notes", await ErrorKeysAsync(await PostPaymentAsync(staff,
            new CreatePaymentRequest(customer.Id, 10m, PaymentMode.Cash, null, null, new string('n', 1001), null))));

        // A mode that does not exist is also refused.
        var badMode = await staff.PostAsJsonAsync(Url, new { customerId = customer.Id, amount = 10, mode = "Bitcoin" });
        Assert.Equal(HttpStatusCode.BadRequest, badMode.StatusCode);

        Assert.Equal(1000m, (await BalanceAsync(staff, customer.Id)).Balance);
        var list = await staff.GetFromJsonAsync<PagedResult<PaymentListItem>>($"{Url}?customerId={customer.Id}", TestJson.Options);
        Assert.Empty(list!.Items);
    }

    [Fact]
    public async Task A_cheque_with_a_number_is_accepted()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 100m);

        var payment = await RecordAsync(staff, NewPayment(customer.Id, 100m, PaymentMode.Cheque, "CHQ 004521"));

        Assert.Equal(PaymentMode.Cheque, payment.Mode);
        Assert.Equal("CHQ 004521", payment.ReferenceNumber);
    }

    [Fact]
    public async Task A_payment_for_an_inactive_customer_is_rejected()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{CustomersUrl}/{customer.Id}/deactivate", null)).StatusCode);

        var response = await PostPaymentAsync(admin, NewPayment(customer.Id, 100m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("inactive", (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Detail);
    }

    // ---------------------------------------------------------------- retries (idempotency)

    [Fact]
    public async Task A_retried_request_returns_the_same_payment_and_credits_only_once()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 1000m);
        var request = NewPayment(customer.Id, 400m, key: Guid.NewGuid());

        var first = await PostPaymentAsync(staff, request);
        var retry = await PostPaymentAsync(staff, request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal((await ReadAsync<PaymentResponse>(first)).Id, (await ReadAsync<PaymentResponse>(retry)).Id);
        Assert.Equal(600m, (await BalanceAsync(staff, customer.Id)).Balance);
        var list = await staff.GetFromJsonAsync<PagedResult<PaymentListItem>>($"{Url}?customerId={customer.Id}", TestJson.Options);
        Assert.Single(list!.Items);
    }

    [Fact]
    public async Task Simultaneous_identical_requests_record_only_one_payment()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 1000m);
        var request = NewPayment(customer.Id, 100m, key: Guid.NewGuid());

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PostPaymentAsync(staff, request)));

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK, $"{r.StatusCode}"));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        var ids = (await Task.WhenAll(responses.Select(ReadAsync<PaymentResponse>))).Select(p => p.Id).Distinct().ToList();
        Assert.Single(ids);
        Assert.Equal(900m, (await BalanceAsync(staff, customer.Id)).Balance);
    }

    [Fact]
    public async Task A_request_id_reused_for_a_different_payment_is_rejected()
    {
        var staff = await ClientAsync();
        var customer = await CreateCustomerAsync(staff, openingDue: 1000m);
        var key = Guid.NewGuid();
        await RecordAsync(staff, NewPayment(customer.Id, 100m, key: key));

        var different = await PostPaymentAsync(staff, NewPayment(customer.Id, 200m, key: key));

        Assert.Equal(HttpStatusCode.Conflict, different.StatusCode);
        Assert.Equal(900m, (await BalanceAsync(staff, customer.Id)).Balance);
    }

    // ---------------------------------------------------------------- permissions

    [Theory]
    [InlineData("GET", Url)]
    [InlineData("POST", Url)]
    [InlineData("GET", Url + "/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", Url + "/00000000-0000-0000-0000-000000000001/reverse")]
    public async Task Anonymous_users_cannot_access_payments(string method, string url)
    {
        var response = await factory.CreateBrowserClient().SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? JsonContent.Create(new { }) : null
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Staff_record_payments_but_only_an_admin_can_reverse_and_payments_cannot_be_edited_or_deleted()
    {
        var staff = await ClientAsync(Roles.Staff);
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(staff, openingDue: 1000m);
        var payment = await RecordAsync(staff, NewPayment(customer.Id, 300m));

        Assert.Equal(HttpStatusCode.Forbidden, (await ReverseAsync(staff, payment.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await admin.DeleteAsync($"{Url}/{payment.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed,
            (await admin.PutAsJsonAsync($"{Url}/{payment.Id}", NewPayment(customer.Id, 1m), TestJson.Options)).StatusCode);
        Assert.Equal(700m, (await BalanceAsync(staff, customer.Id)).Balance);
    }

    [Fact]
    public async Task A_payment_entry_cannot_be_reversed_from_the_ledger_only_by_reversing_the_payment()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 1000m);
        await RecordAsync(admin, NewPayment(customer.Id, 300m));
        var entryId = (await LedgerAsync(admin, customer.Id)).Entries.Items.Single(e => e.EntryType == LedgerEntryType.Payment).Id;

        var response = await admin.PostAsJsonAsync($"{CustomersUrl}/{customer.Id}/ledger/{entryId}/reverse",
            new ReverseEntryRequest("Trying to undo the payment directly", null), TestJson.Options);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(700m, (await BalanceAsync(admin, customer.Id)).Balance);
    }

    // ---------------------------------------------------------------- reverse

    [Fact]
    public async Task Reversing_restores_the_due_amount_and_keeps_the_history()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 1000m);
        var payment = await RecordAsync(admin, NewPayment(customer.Id, 400m, PaymentMode.Cheque, "CHQ 1001"));
        Assert.Equal(600m, (await BalanceAsync(admin, customer.Id)).Balance);

        var response = await ReverseAsync(admin, payment.Id, "  Cheque   bounced ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var reversed = await ReadAsync<PaymentResponse>(response);
        Assert.Equal(PaymentStatus.Reversed, reversed.Status);
        Assert.Equal("Cheque bounced", reversed.ReversalReason);
        Assert.NotNull(reversed.ReversedAtUtc);
        Assert.NotNull(reversed.ReversedBy);
        Assert.Equal(Today, reversed.ReversalDate);
        Assert.Equal(400m, reversed.Amount); // the payment itself is untouched
        Assert.Equal(1000m, reversed.CustomerBalance.Balance);

        // The khata shows the original credit AND the reversing debit.
        var ledger = await LedgerAsync(admin, customer.Id);
        var payments = ledger.Entries.Items.Where(e => e.EntryType is LedgerEntryType.Payment or LedgerEntryType.PaymentReversal).ToList();
        Assert.Equal([LedgerEntryType.Payment, LedgerEntryType.PaymentReversal], payments.Select(e => e.EntryType));
        Assert.Equal(400m, payments[1].Debit);
        Assert.Equal(payments[0].Id, payments[1].ReversesEntryId);
        Assert.Equal(payment.ReceiptNumber, payments[1].ReferenceNumber);
        Assert.Equal(payment.Id, payments[1].PaymentId); // the reversal row also points to the receipt
        Assert.Equal(0m, ledger.Summary.TotalReceived); // the reversed pair is left out of the totals

        // The payment is still listed (history retained).
        var list = await admin.GetFromJsonAsync<PagedResult<PaymentListItem>>($"{Url}?customerId={customer.Id}", TestJson.Options);
        Assert.Equal(PaymentStatus.Reversed, Assert.Single(list!.Items).Status);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(1, await db.Payments.CountAsync(p => p.Id == payment.Id));
            Assert.Equal(2, await db.LedgerEntries.CountAsync(e => e.PaymentId == payment.Id));
            Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.Action == "Payment.Reversed" && a.EntityId == payment.Id.ToString()));
        }
    }

    [Fact]
    public async Task A_payment_can_be_reversed_only_once()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 1000m);
        var payment = await RecordAsync(admin, NewPayment(customer.Id, 400m));

        var first = await ReverseAsync(admin, payment.Id);
        var second = await ReverseAsync(admin, payment.Id);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(1000m, (await BalanceAsync(admin, customer.Id)).Balance);
    }

    [Fact]
    public async Task Simultaneous_reversals_restore_the_balance_only_once()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 1000m);
        var payment = await RecordAsync(admin, NewPayment(customer.Id, 250m));

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ReverseAsync(admin, payment.Id)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(1000m, (await BalanceAsync(admin, customer.Id)).Balance);
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            Assert.Equal(1, await db.LedgerEntries.CountAsync(e => e.PaymentId == payment.Id && e.EntryType == LedgerEntryType.PaymentReversal));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ok")]
    [InlineData("....")]
    public async Task Reversing_needs_a_meaningful_reason(string reason)
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 1000m);
        var payment = await RecordAsync(admin, NewPayment(customer.Id, 400m));

        var response = await ReverseAsync(admin, payment.Id, reason);

        Assert.Contains("reason", await ErrorKeysAsync(response));
        Assert.Equal(600m, (await BalanceAsync(admin, customer.Id)).Balance);
    }

    [Fact]
    public async Task Reversal_date_rules_are_enforced()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 1000m);
        var payment = await RecordAsync(admin, NewPayment(customer.Id, 100m, date: Today.AddDays(-5)));

        var beforePayment = await admin.PostAsJsonAsync($"{Url}/{payment.Id}/reverse",
            new ReversePaymentRequest("Reversed with a silly date", Today.AddDays(-6)), TestJson.Options);
        var future = await admin.PostAsJsonAsync($"{Url}/{payment.Id}/reverse",
            new ReversePaymentRequest("Reversed with a future date", Today.AddDays(2)), TestJson.Options);
        var onPaymentDay = await admin.PostAsJsonAsync($"{Url}/{payment.Id}/reverse",
            new ReversePaymentRequest("Reversed on the payment day", Today.AddDays(-5)), TestJson.Options);

        Assert.Contains("reversalDate", await ErrorKeysAsync(beforePayment));
        Assert.Contains("reversalDate", await ErrorKeysAsync(future));
        Assert.Equal(HttpStatusCode.OK, onPaymentDay.StatusCode);
        Assert.Equal(Today.AddDays(-5), (await ReadAsync<PaymentResponse>(onPaymentDay)).ReversalDate);
    }

    [Fact]
    public async Task Reversing_an_unknown_payment_returns_404()
    {
        var admin = await ClientAsync(Roles.Admin);

        Assert.Equal(HttpStatusCode.NotFound, (await ReverseAsync(admin, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task A_payment_of_an_inactive_customer_cannot_be_reversed_until_they_are_activated()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 500m);
        var payment = await RecordAsync(admin, NewPayment(customer.Id, 500m)); // balance 0 → can be deactivated
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{CustomersUrl}/{customer.Id}/deactivate", null)).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, (await ReverseAsync(admin, payment.Id)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"{CustomersUrl}/{customer.Id}/activate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(admin, payment.Id)).StatusCode);
    }

    // ---------------------------------------------------------------- the whole flow

    [Fact]
    public async Task Customer_to_sale_to_payment_to_cancellation_to_reversal_keeps_the_khata_correct()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 1000m);

        var sale = await SellAsync(admin, customer.Id, price: 10_000m);
        Assert.Equal(11_000m, (await BalanceAsync(admin, customer.Id)).Balance);

        var payment = await RecordAsync(admin, NewPayment(customer.Id, 4_000m, PaymentMode.BankTransfer, "NEFT 778812"));
        Assert.Equal(7_000m, (await BalanceAsync(admin, customer.Id)).Balance);

        // The sale is cancelled after part payment: the customer is now owed an advance.
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync($"/api/v1/sales/{sale.Id}/cancel",
            new CancelSaleRequest("Customer returned the goods", null), TestJson.Options)).StatusCode);
        var afterCancel = await BalanceAsync(admin, customer.Id);
        Assert.Equal(-3_000m, afterCancel.Balance);
        Assert.Equal(BalanceStatus.Advance, afterCancel.Status);

        // The payment is then reversed (refund paid back): back to the opening dues.
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(admin, payment.Id, "Refunded in cash to the customer")).StatusCode);
        var finalBalance = await BalanceAsync(admin, customer.Id);
        Assert.Equal(1_000m, finalBalance.Balance);

        // The khata equals the sum of its entries, and the running balance on the last row agrees.
        var ledger = await LedgerAsync(admin, customer.Id);
        Assert.Equal(ledger.Entries.Items.Sum(e => e.Debit - e.Credit), finalBalance.Balance);
        Assert.Equal(finalBalance.Balance, ledger.Entries.Items.Last().Balance);
        Assert.Equal(5, ledger.Entries.TotalCount); // opening, sale, payment, cancellation, payment reversal
    }

    // ---------------------------------------------------------------- list

    [Fact]
    public async Task Search_filters_sorting_and_paging_work()
    {
        var staff = await ClientAsync();
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(staff, openingDue: 100_000m);
        var other = await CreateCustomerAsync(staff, openingDue: 100_000m);
        var oldest = await RecordAsync(staff, NewPayment(customer.Id, 100m, PaymentMode.Cash, date: Today.AddDays(-20)));
        var middle = await RecordAsync(staff, NewPayment(customer.Id, 500m, PaymentMode.Upi, "UPI-MID-" + Guid.NewGuid().ToString("N")[..6], Today.AddDays(-10)));
        var newest = await RecordAsync(staff, NewPayment(customer.Id, 300m, PaymentMode.Cash, date: Today));
        var otherPayment = await RecordAsync(staff, NewPayment(other.Id, 200m));
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(admin, middle.Id)).StatusCode);

        async Task<PagedResult<PaymentListItem>> ListAsync(string query) =>
            (await staff.GetFromJsonAsync<PagedResult<PaymentListItem>>($"{Url}?customerId={customer.Id}{query}", TestJson.Options))!;

        Assert.Equal([newest.Id, middle.Id, oldest.Id], (await ListAsync("")).Items.Select(p => p.Id)); // newest first
        Assert.Equal([oldest.Id, middle.Id, newest.Id], (await ListAsync("&sortDirection=Asc")).Items.Select(p => p.Id));
        Assert.Equal([middle.Id, newest.Id, oldest.Id], (await ListAsync("&sortBy=Amount&sortDirection=Desc")).Items.Select(p => p.Id));
        Assert.Equal([middle.Id], (await ListAsync("&status=Reversed")).Items.Select(p => p.Id));
        Assert.Equal([newest.Id, oldest.Id], (await ListAsync("&status=Active")).Items.Select(p => p.Id));
        Assert.Equal([middle.Id], (await ListAsync("&mode=Upi")).Items.Select(p => p.Id));
        Assert.Equal([newest.Id, oldest.Id], (await ListAsync("&mode=Cash")).Items.Select(p => p.Id));
        Assert.Equal([middle.Id], (await ListAsync($"&from={Today.AddDays(-15):yyyy-MM-dd}&to={Today.AddDays(-5):yyyy-MM-dd}")).Items.Select(p => p.Id));
        Assert.Equal([newest.Id], (await ListAsync($"&search={newest.ReceiptNumber}")).Items.Select(p => p.Id));
        Assert.Equal([middle.Id], (await ListAsync($"&search={middle.ReferenceNumber}")).Items.Select(p => p.Id));

        var page2 = await ListAsync("&page=2&pageSize=2");
        Assert.Equal(3, page2.TotalCount);
        Assert.Equal(2, page2.TotalPages);
        Assert.Equal([oldest.Id], page2.Items.Select(p => p.Id));

        // Search by customer name; the list shows who paid how much.
        var byName = await staff.GetFromJsonAsync<PagedResult<PaymentListItem>>($"{Url}?search={Uri.EscapeDataString(other.Name)}", TestJson.Options);
        var found = Assert.Single(byName!.Items);
        Assert.Equal(otherPayment.Id, found.Id);
        Assert.Equal(other.Code, found.CustomerCode);
        Assert.Equal(200m, found.Amount);
    }

    [Theory]
    [InlineData("?pageSize=500")]
    [InlineData("?pageSize=0")]
    [InlineData("?page=0")]
    [InlineData("?sortBy=Bogus")]
    [InlineData("?status=Maybe")]
    [InlineData("?mode=Bitcoin")]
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
        var customer = await CreateCustomerAsync(staff, openingDue: 100m);
        await RecordAsync(staff, NewPayment(customer.Id, 10m));

        var result = await staff.GetFromJsonAsync<PagedResult<PaymentListItem>>(
            $"{Url}?search={Uri.EscapeDataString("%")}", TestJson.Options);

        Assert.Empty(result!.Items);
    }

    [Fact]
    public async Task Unknown_payment_returns_404()
    {
        var staff = await ClientAsync();

        Assert.Equal(HttpStatusCode.NotFound, (await staff.GetAsync($"{Url}/{Guid.NewGuid()}")).StatusCode);
    }

    // ---------------------------------------------------------------- database safety nets

    [Fact]
    public async Task The_database_refuses_a_second_credit_for_one_payment()
    {
        var admin = await ClientAsync(Roles.Admin);
        var customer = await CreateCustomerAsync(admin, openingDue: 1000m);
        var payment = await RecordAsync(admin, NewPayment(customer.Id, 100m));

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            db.LedgerEntries.Add(new Furniture.Domain.Entities.LedgerEntry
            {
                CustomerId = customer.Id,
                EntryDate = Today,
                EntryType = LedgerEntryType.Payment,
                Credit = 100m,
                Description = "Duplicate credit attempt",
                PaymentId = payment.Id
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        Assert.Equal(900m, (await BalanceAsync(admin, customer.Id)).Balance);
    }
}
