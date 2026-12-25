using System.Net;
using System.Text;
using Furniture.Application.Common;
using Furniture.Tests.Infrastructure;

namespace Furniture.Tests.Hardening;

/// <summary>
/// Found by the Phase 12 end-to-end run: a broken request body used to answer with
/// "The JSON value could not be converted to Furniture.Application.DTOs.Customers.CreateCustomerRequest. Path: ...",
/// which tells a stranger the names of the program's internal classes. Every kind of broken body must now
/// give a plain 400 that names no class, namespace or parser position.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class JsonErrorMessageTests(ApiFactory factory)
{
    public static TheoryData<string, string> BrokenBodies => new()
    {
        { "/api/v1/customers", "{ \"name\": \"x\", " },                                         // cut off after a comma
        { "/api/v1/customers", "{ \"name\": \"Ramesh\", \"phone\": " },                          // cut off after a colon
        { "/api/v1/customers", "[]" },                                                          // a list instead of an object
        { "/api/v1/customers", "\"just text\"" },                                               // a string instead of an object
        { "/api/v1/customers", "{ \"name\": 5, \"phone\": true }" },                            // wrong value types
        { "/api/v1/sales", "{ \"customerId\": \"not-a-guid\", \"lines\": [] }" },               // text where a GUID belongs
        { "/api/v1/sales", "{ \"customerId\": \"00000000-0000-0000-0000-000000000001\", \"lines\": [{ \"itemId\": \"00000000-0000-0000-0000-000000000002\", \"quantity\": \"many\", \"discountAmount\": 0 }] }" },
        { "/api/v1/payments", "{ \"customerId\": \"00000000-0000-0000-0000-000000000001\", \"amount\": \"abc\", \"mode\": \"Cash\" }" },
        { "/api/v1/payments", "{ \"customerId\": \"00000000-0000-0000-0000-000000000001\", \"amount\": 10, \"mode\": \"Bitcoin\" }" }, // unknown enum word
        { "/api/v1/payments", "{ \"customerId\": \"00000000-0000-0000-0000-000000000001\", \"amount\": 10, \"mode\": \"Cash\", \"paymentDate\": \"31-31-2026\" }" },
        { "/api/v1/users", "{ \"userName\": 1, \"role\": [] }" },
    };

    [Theory]
    [MemberData(nameof(BrokenBodies))]
    public async Task A_broken_body_gets_a_plain_400_that_names_no_internal_class(string url, string body)
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

        var response = await admin.PostAsync(url, new StringContent(body, Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        foreach (var leak in new[] { "Furniture", "System.", "Microsoft.", "Path:", "LineNumber", "BytePositionInLine", "JsonException", "converted to", ".cs:line", "StackTrace" })
        {
            Assert.DoesNotContain(leak, text);
        }
    }
}
