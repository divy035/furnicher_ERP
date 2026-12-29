using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Items;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Sales;
using Furniture.Tests.Infrastructure;

namespace Furniture.Tests.Hardening;

/// <summary>
/// "Search by" on the list screens (searchIn=...): the same text finds a row when the chosen field holds it, and
/// nothing when it is only in another field. The default (All) searches every field, exactly as before.
/// Runs against the real API and database, and the Excel export of a list follows the same choice.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SearchInTests(ApiFactory factory)
{
    private async Task<HttpClient> AdminAsync() =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

    private static async Task<int> CountAsync(HttpClient client, string list, string search, string? searchIn, string extra = "")
    {
        var url = $"/api/v1/{list}?search={Uri.EscapeDataString(search)}{(searchIn is null ? "" : "&searchIn=" + searchIn)}{extra}";
        var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {url} → {(int)response.StatusCode}");
        return (await response.ReadAsync<PagedResult<object>>()).TotalCount;
    }

    [Fact]
    public async Task Customers_name_code_or_phone()
    {
        var admin = await AdminAsync();
        var token = BusinessData.LetterToken();
        var customer = await admin.NewCustomerAsync("SearchIn Customer " + token);

        Assert.Equal(1, await CountAsync(admin, "customers", token, null));
        Assert.Equal(1, await CountAsync(admin, "customers", token, "All"));
        Assert.Equal(1, await CountAsync(admin, "customers", token, "Name"));
        Assert.Equal(0, await CountAsync(admin, "customers", token, "Code"));
        Assert.Equal(0, await CountAsync(admin, "customers", token, "Phone")); // no digits: a phone search finds nothing

        Assert.Equal(1, await CountAsync(admin, "customers", customer.Phone, "Phone"));
        Assert.Equal(0, await CountAsync(admin, "customers", customer.Phone, "Name"));
        Assert.Equal(1, await CountAsync(admin, "customers", customer.Code, "Code", "&status=All"));
    }

    [Fact]
    public async Task Items_name_code_or_category()
    {
        var admin = await AdminAsync();
        var item = await admin.NewItemAsync();
        var token = item.Name.Split(' ')[^1];

        Assert.Equal(1, await CountAsync(admin, "items", token, "Name"));
        Assert.Equal(0, await CountAsync(admin, "items", token, "Code"));
        Assert.Equal(0, await CountAsync(admin, "items", token, "Category"));
        Assert.Equal(1, await CountAsync(admin, "items", item.Code, "Code"));
        Assert.Equal(0, await CountAsync(admin, "items", item.Code, "Name"));
    }

    [Fact]
    public async Task Invoices_number_or_customer()
    {
        var admin = await AdminAsync();
        var token = BusinessData.LetterToken();
        var customer = await admin.NewCustomerAsync("SearchIn Buyer " + token);
        var sale = await admin.NewSaleAsync(customer.Id, await admin.NewItemAsync());

        Assert.Equal(1, await CountAsync(admin, "sales", token, "CustomerName"));
        Assert.Equal(0, await CountAsync(admin, "sales", token, "Number"));
        Assert.Equal(1, await CountAsync(admin, "sales", sale.InvoiceNumber, "Number"));
        Assert.Equal(0, await CountAsync(admin, "sales", sale.InvoiceNumber, "CustomerName"));
        Assert.Equal(1, await CountAsync(admin, "sales", customer.Code, "CustomerCode"));
        Assert.Equal(1, await CountAsync(admin, "sales", customer.Phone, "Phone"));
        Assert.Equal(0, await CountAsync(admin, "sales", customer.Phone, "Number"));
    }

    [Fact]
    public async Task Receipts_number_also_finds_the_reference_number()
    {
        var admin = await AdminAsync();
        var token = BusinessData.LetterToken();
        var customer = await admin.NewCustomerAsync("SearchIn Payer " + token);
        var payment = await admin.NewPaymentAsync(customer.Id, 500m, reference: "UPI" + token.ToUpperInvariant());

        Assert.Equal(1, await CountAsync(admin, "payments", payment.ReceiptNumber, "Number"));
        Assert.Equal(1, await CountAsync(admin, "payments", "UPI" + token, "Number")); // the reference counts as a number
        Assert.Equal(0, await CountAsync(admin, "payments", "UPI" + token, "CustomerName"));
        Assert.Equal(1, await CountAsync(admin, "payments", "Payer " + token, "CustomerName"));
        Assert.Equal(0, await CountAsync(admin, "payments", "Payer " + token, "Phone"));
    }

    [Fact]
    public async Task Quotations_number_party_or_address()
    {
        var admin = await AdminAsync();
        var party = BusinessData.LetterToken();
        var place = BusinessData.LetterToken();
        var request = new SaveQuotationRequest(null, "Party " + party, "Road " + place, null, [new("Table", 48m, 24m, null, 1, 500m)], null);
        var quotation = await (await admin.PostAsJsonAsync("/api/v1/quotations", request, TestJson.Options)).ReadAsync<QuotationResponse>();

        Assert.Equal(1, await CountAsync(admin, "quotations", party, "Party"));
        Assert.Equal(0, await CountAsync(admin, "quotations", party, "Address"));
        Assert.Equal(1, await CountAsync(admin, "quotations", place, "Address"));
        Assert.Equal(0, await CountAsync(admin, "quotations", place, "Number"));
        Assert.Equal(1, await CountAsync(admin, "quotations", quotation.QuotationNumber, "Number"));
    }

    [Theory]
    [InlineData("customers")]
    [InlineData("items")]
    [InlineData("sales")]
    [InlineData("payments")]
    [InlineData("quotations")]
    public async Task An_unknown_search_field_is_a_400(string list)
    {
        var admin = await AdminAsync();
        var response = await admin.GetAsync($"/api/v1/{list}?search=abc&searchIn=Password");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_Excel_export_of_a_list_uses_the_same_search_field()
    {
        var admin = await AdminAsync();
        var token = BusinessData.LetterToken();
        var customer = await admin.NewCustomerAsync("SearchIn Export " + token);
        await admin.NewSaleAsync(customer.Id, await admin.NewItemAsync());

        async Task<int> InvoiceRowsAsync(string searchIn)
        {
            var response = await admin.GetAsync($"/api/v1/sales/export.xlsx?search={token}&searchIn={searchIn}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var workbook = new XLWorkbook(new MemoryStream(await response.Content.ReadAsByteArrayAsync()));
            return workbook.Worksheet(1).CellsUsed().Count(cell => cell.GetString() == customer.Name);
        }

        Assert.Equal(1, await InvoiceRowsAsync("CustomerName"));
        Assert.Equal(0, await InvoiceRowsAsync("Number"));
    }
}
