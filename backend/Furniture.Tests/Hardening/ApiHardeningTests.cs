using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Furniture.Application.Common;
using Furniture.Infrastructure.Identity;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Furniture.Tests.Hardening;

/// <summary>
/// Phase 8 hardening checks that apply to the WHOLE API, so a new endpoint added later is covered automatically:
/// authorization on every endpoint, protective headers, one safe error format, and hostile input.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed partial class ApiHardeningTests(ApiFactory factory)
{
    private sealed record EndpointInfo(string Name, string Method, string Url, bool AllowsAnonymous, bool AdminOnly);

    /// <summary>Every controller action, with its HTTP method, a callable URL and what protects it.</summary>
    private List<EndpointInfo> AllEndpoints()
    {
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();
        var result = new List<EndpointInfo>();
        foreach (var endpoint in dataSource.Endpoints.OfType<RouteEndpoint>())
        {
            var action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>();
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
            if (action is null || methods is null)
            {
                continue;
            }

            // An id becomes a new Guid; the file format of a download ("{format:regex(^(xlsx|pdf)$)}") becomes "xlsx",
            // because any other value does not match the route at all (404) and would hide the permission check.
            var url = "/" + RouteParameter().Replace(endpoint.RoutePattern.RawText!,
                match => match.Value.StartsWith("{format", StringComparison.Ordinal) ? "xlsx" : Guid.NewGuid().ToString());
            var anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            // Super-Admin-only endpoints (tenant management) must refuse a business Staff user too.
            var adminOnly = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Any(a => a.Policy is Policies.AdminOnly or Policies.SuperAdminOnly);
            foreach (var method in methods)
            {
                result.Add(new EndpointInfo($"{action.ControllerName}.{action.ActionName}", method, url, anonymous, adminOnly));
            }
        }
        return result;
    }

    [GeneratedRegex(@"\{[^}]+\}")]
    private static partial Regex RouteParameter();

    private static HttpRequestMessage Request(EndpointInfo e) => new(new HttpMethod(e.Method), e.Url)
    {
        Content = e.Method is "POST" or "PUT" or "PATCH" ? JsonContent.Create(new { }) : null
    };

    // ---------------------------------------------------------------- authorization review

    [Fact]
    public async Task Only_health_login_refresh_and_logout_are_open_to_anonymous_callers()
    {
        var endpoints = AllEndpoints();

        var open = endpoints.Where(e => e.AllowsAnonymous).Select(e => $"{e.Method} {e.Name}").Order().ToList();

        Assert.Equal(["GET Health.Get", "POST Auth.Login", "POST Auth.Logout", "POST Auth.Refresh"], open);
        Assert.True(endpoints.Count > 50, $"Expected to find every endpoint, found {endpoints.Count}.");
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Every_other_endpoint_refuses_anonymous_callers_with_401()
    {
        var anonymous = factory.CreateBrowserClient();
        var failures = new List<string>();

        foreach (var endpoint in AllEndpoints().Where(e => !e.AllowsAnonymous))
        {
            var response = await anonymous.SendAsync(Request(endpoint));
            if (response.StatusCode != HttpStatusCode.Unauthorized)
            {
                failures.Add($"{endpoint.Method} {endpoint.Url} ({endpoint.Name}) → {(int)response.StatusCode}");
            }
        }

        Assert.True(failures.Count == 0, "Reachable without logging in:\n" + string.Join("\n", failures));
    }

    [Fact]
    public async Task Every_admin_only_endpoint_refuses_staff_with_403_and_every_other_endpoint_lets_staff_in()
    {
        var staff = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Staff));
        var failures = new List<string>();
        var adminOnlyCount = 0;

        foreach (var endpoint in AllEndpoints().Where(e => !e.AllowsAnonymous))
        {
            var response = await staff.SendAsync(Request(endpoint));
            if (endpoint.AdminOnly)
            {
                adminOnlyCount++;
                if (response.StatusCode != HttpStatusCode.Forbidden)
                {
                    failures.Add($"Staff can reach admin-only {endpoint.Method} {endpoint.Url} ({endpoint.Name}) → {(int)response.StatusCode}");
                }
            }
            else if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                failures.Add($"Staff are refused {endpoint.Method} {endpoint.Url} ({endpoint.Name}) → {(int)response.StatusCode}");
            }
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.True(adminOnlyCount >= 15, $"Expected many admin-only endpoints, found {adminOnlyCount}.");
    }

    [Fact]
    public async Task A_garbage_or_tampered_token_is_refused_everywhere()
    {
        var client = factory.CreateBrowserClient();
        var real = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));
        var token = real.DefaultRequestHeaders.Authorization!.Parameter!;
        var tampered = token[..^3] + (token[^1] == 'A' ? "BBB" : "AAA");

        foreach (var bad in new[] { "garbage", "a.b.c", tampered, "" })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/customers");
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + bad);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(request)).StatusCode);
        }
    }

    /// <summary>
    /// Builds a token with the same claims as a real login, then lets a test break exactly ONE thing.
    /// </summary>
    private async Task<string> ForgeAdminTokenAsync(
        string? signingKey = null, string? issuer = null, string? audience = null,
        TimeSpan? expiresIn = null, string? securityStamp = null)
    {
        var real = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(real.DefaultRequestHeaders.Authorization!.Parameter!);
        var settings = factory.Services.GetRequiredService<IOptions<JwtSettings>>().Value;

        var lifetime = expiresIn ?? TimeSpan.FromMinutes(10);
        var now = DateTime.UtcNow;
        // An already-expired token needs a start time before its end time, so start it 1 hour before it ends.
        var expires = now.Add(lifetime);
        var notBefore = expires.AddHours(-1);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer ?? settings.Issuer,
            Audience = audience ?? settings.Audience,
            IssuedAt = notBefore,
            NotBefore = notBefore,
            Expires = expires,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = jwt.GetClaim("sub").Value,
                ["name"] = jwt.GetClaim("name").Value,
                ["full_name"] = jwt.GetClaim("full_name").Value,
                ["sstamp"] = securityStamp ?? jwt.GetClaim("sstamp").Value,
                ["role"] = new[] { "Admin" },
                ["tenant_id"] = jwt.GetClaim("tenant_id").Value,
                ["tenant_code"] = jwt.GetClaim("tenant_code").Value
            },
            SigningCredentials = new SigningCredentials(
                TokenService.CreateSigningKey(signingKey ?? settings.SigningKey), SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private async Task<HttpStatusCode> CallWithTokenAsync(string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/customers");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
        return (await factory.CreateBrowserClient().SendAsync(request)).StatusCode;
    }

    [Fact]
    public async Task A_correctly_forged_control_token_is_accepted_so_the_refusals_below_prove_something()
    {
        // Same key, issuer, audience and stamp as a real login: the server must accept it.
        // If this fails, the helper is wrong and the "refused" tests below would pass for the wrong reason.
        Assert.Equal(HttpStatusCode.OK, await CallWithTokenAsync(await ForgeAdminTokenAsync()));
    }

    [Fact]
    public async Task An_expired_token_is_refused()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await CallWithTokenAsync(await ForgeAdminTokenAsync(expiresIn: TimeSpan.FromMinutes(-10))));
    }

    [Fact]
    public async Task A_token_signed_with_a_different_key_is_refused()
    {
        var otherKey = "an-attacker-key-" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.Unauthorized, await CallWithTokenAsync(await ForgeAdminTokenAsync(signingKey: otherKey)));
    }

    [Fact]
    public async Task A_token_for_another_issuer_or_audience_is_refused()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, await CallWithTokenAsync(await ForgeAdminTokenAsync(issuer: "SomeoneElse")));
        Assert.Equal(HttpStatusCode.Unauthorized, await CallWithTokenAsync(await ForgeAdminTokenAsync(audience: "SomeoneElse")));
    }

    [Fact]
    public async Task A_token_with_an_outdated_security_stamp_is_refused()
    {
        // The stamp changes when a user's password or role changes or the account is deactivated.
        Assert.Equal(HttpStatusCode.Unauthorized, await CallWithTokenAsync(await ForgeAdminTokenAsync(securityStamp: "OLD-STAMP")));
    }

    [Fact]
    public async Task An_unsigned_alg_none_token_is_refused()
    {
        // The classic attack: claim "no signature needed" and hope the server believes it.
        static string B64(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var exp = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds();
        var settings = factory.Services.GetRequiredService<IOptions<JwtSettings>>().Value;
        var token = B64("{\"alg\":\"none\",\"typ\":\"JWT\"}") + "." +
                    B64($"{{\"sub\":\"{Guid.NewGuid()}\",\"role\":\"Admin\",\"iss\":\"{settings.Issuer}\",\"aud\":\"{settings.Audience}\",\"exp\":{exp}}}") + ".";

        Assert.Equal(HttpStatusCode.Unauthorized, await CallWithTokenAsync(token));
    }

    // ---------------------------------------------------------------- protective headers

    [Fact]
    public async Task Api_responses_carry_protective_headers_and_are_never_cached()
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

        foreach (var response in new[]
                 {
                     await factory.CreateBrowserClient().GetAsync("/api/v1/health"),        // 200, anonymous
                     await factory.CreateBrowserClient().GetAsync("/api/v1/customers"),     // 401
                     await admin.GetAsync("/api/v1/customers"),                             // 200, JSON
                     await admin.GetAsync("/api/v1/customers/" + Guid.NewGuid()),           // 404
                     await admin.GetAsync("/api/v1/reports/sales.csv")                      // a file download
                 })
        {
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
            Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
            Assert.Equal("default-src 'none'; frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
            Assert.True(response.Headers.CacheControl!.NoStore, "Cache-Control must contain no-store.");
            Assert.False(response.Headers.Contains("Server"), "The server software should not be advertised.");
        }
    }

    [Fact]
    public async Task Swagger_in_development_still_loads_and_only_gets_the_basic_headers()
    {
        var response = await factory.CreateBrowserClient().GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.False(response.Headers.Contains("Content-Security-Policy")); // would break Swagger UI's own scripts
    }

    // ---------------------------------------------------------------- one safe error format

    private static async Task AssertSafeProblemAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("\"status\":" + (int)expected, body);
        Assert.Contains("traceId", body);
        // No stack traces, file paths, SQL or framework names ever reach the client.
        foreach (var leak in new[] { "StackTrace", "   at ", "Furniture.", "System.", "Microsoft.", "SELECT ", "Exception", ".cs:line" })
        {
            Assert.DoesNotContain(leak, body);
        }
    }

    [Fact]
    public async Task Malformed_json_returns_a_safe_400()
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

        var response = await admin.PostAsync("/api/v1/customers",
            new StringContent("{ \"name\": \"Ramesh\", \"phone\": ", Encoding.UTF8, "application/json"));

        await AssertSafeProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_wrong_content_type_returns_a_safe_415()
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

        var response = await admin.PostAsync("/api/v1/customers", new StringContent("name=Ramesh", Encoding.UTF8, "text/plain"));

        await AssertSafeProblemAsync(response, HttpStatusCode.UnsupportedMediaType);
    }

    [Fact]
    public async Task Unknown_routes_and_wrong_methods_return_safe_problem_responses()
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

        await AssertSafeProblemAsync(await admin.GetAsync("/api/v1/no-such-thing"), HttpStatusCode.NotFound);
        await AssertSafeProblemAsync(await admin.DeleteAsync("/api/v1/customers/" + Guid.NewGuid()), HttpStatusCode.MethodNotAllowed);
        await AssertSafeProblemAsync(await admin.PutAsJsonAsync("/api/v1/sales/" + Guid.NewGuid(), new { }), HttpStatusCode.MethodNotAllowed);
        await AssertSafeProblemAsync(await admin.GetAsync("/api/v1/customers/not-a-guid"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Validation_errors_use_one_format_with_camel_case_field_names()
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

        var response = await admin.PostAsJsonAsync("/api/v1/sales",
            new { customerId = Guid.NewGuid(), lines = new[] { new { itemId = Guid.Empty, quantity = 0 } } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var errors = (await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>())!.Errors;
        Assert.Contains("lines[0].itemId", errors.Keys);
        Assert.Contains("lines[0].quantity", errors.Keys);
        Assert.DoesNotContain(errors.Keys, key => char.IsUpper(key[0]) || key.Contains(".Q") || key.Contains(".I"));
    }

    // ---------------------------------------------------------------- hostile input

    [Theory]
    [InlineData("/api/v1/customers")]
    [InlineData("/api/v1/items")]
    [InlineData("/api/v1/sales")]
    [InlineData("/api/v1/payments")]
    [InlineData("/api/v1/reports/outstanding")]
    public async Task Hostile_search_text_is_treated_as_plain_text_and_never_causes_an_error(string path)
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

        foreach (var search in new[]
                 {
                     "'; DROP TABLE Customers;--", "' OR '1'='1", "%", "_", "[a-z]", "\\", "<script>alert(1)</script>",
                     "रमेश", "😀", new string('x', 100), "\u0001\u0002", "%00"
                 })
        {
            var response = await admin.GetAsync($"{path}?search={Uri.EscapeDataString(search)}");
            Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest,
                $"{path}?search={search} → {(int)response.StatusCode}");
        }

        // Nothing was dropped.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/customers")).StatusCode);
    }

    [Fact]
    public async Task Hostile_text_in_a_form_is_stored_as_text_and_returned_unchanged_as_json()
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));
        const string name = "Ramesh <script>alert(1)</script> & Sons";

        var created = await admin.NewCustomerAsync(name);

        Assert.Equal(name, created.Name);
        var raw = await admin.GetStringAsync($"/api/v1/customers/{created.Id}");
        Assert.Contains("application/json", (await admin.GetAsync($"/api/v1/customers/{created.Id}")).Content.Headers.ContentType!.ToString());
        // The text is returned as JSON data, never as HTML: the content type is json, nosniff stops the browser
        // from guessing, and the CSP forbids scripts. (Whether < is also escaped as < depends on the serializer.)
        Assert.True(raw.Contains("\\u003Cscript\\u003E") || raw.Contains("<script>alert(1)</script>"), raw);
    }

    [Fact]
    public async Task A_too_long_text_field_is_rejected_not_truncated_silently()
    {
        var admin = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

        var response = await admin.PostAsJsonAsync("/api/v1/customers",
            new { name = new string('a', 5000), phone = "9876543210" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
