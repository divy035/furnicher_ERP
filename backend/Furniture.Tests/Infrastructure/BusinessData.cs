using System.Net;
using System.Net.Http.Json;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Items;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.DTOs.Sales;
using Furniture.Domain.Enums;

namespace Furniture.Tests.Infrastructure;

/// <summary>
/// Small helpers that create real business data through the real API (customer → item → sale → payment),
/// so report and flow tests read like what a shop owner does.
/// </summary>
public static class BusinessData
{
    public static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));

    /// <summary>Letters only: a search term with 3+ digits is treated as a phone number.</summary>
    public static string LetterToken() =>
        new(Guid.NewGuid().ToString("N")[..8].Select(c => (char)('g' + (c % 16) % 10)).ToArray());

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(TestJson.Options))!;

    public static async Task<CustomerResponse> NewCustomerAsync(this HttpClient client, string? name = null,
        decimal openingDue = 0m)
    {
        var opening = openingDue > 0
            ? new OpeningBalanceRequest(openingDue, OpeningBalanceType.Due, Today.AddDays(-3), null)
            : null;
        var request = new CreateCustomerRequest(name ?? "Flow Customer " + LetterToken(),
            "9" + Random.Shared.NextInt64(100_000_000, 999_999_999), null, null, null, opening);
        var response = await client.PostAsJsonAsync("/api/v1/customers", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<CustomerResponse>();
    }

    public static async Task<ItemResponse> NewItemAsync(this HttpClient client, decimal price = 1000m, decimal stock = 100m)
    {
        var request = new CreateItemRequest("F" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant(),
            "Flow Item " + LetterToken(), null, null, "pcs", price, null, true, stock);
        var response = await client.PostAsJsonAsync("/api/v1/items", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<ItemResponse>();
    }

    public static async Task<SaleResponse> NewSaleAsync(this HttpClient client, Guid customerId, ItemResponse item,
        decimal quantity = 1m, DateOnly? date = null, decimal discount = 0m)
    {
        var request = new CreateSaleRequest(customerId, date, [new SaleLineRequest(item.Id, quantity, null, discount)], null, null);
        var response = await client.PostAsJsonAsync("/api/v1/sales", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<SaleResponse>();
    }

    public static async Task<PaymentResponse> NewPaymentAsync(this HttpClient client, Guid customerId, decimal amount,
        PaymentMode mode = PaymentMode.Cash, DateOnly? date = null, string? reference = null)
    {
        var request = new CreatePaymentRequest(customerId, amount, mode, date, reference, null, null);
        var response = await client.PostAsJsonAsync("/api/v1/payments", request, TestJson.Options);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<PaymentResponse>();
    }
}
