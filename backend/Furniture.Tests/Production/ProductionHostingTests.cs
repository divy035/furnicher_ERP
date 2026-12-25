using System.Net;
using System.Net.Http.Json;
using Furniture.Api.Controllers;
using Furniture.Api.Middleware;
using Furniture.Application.Common;
using Furniture.Infrastructure.Identity;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Furniture.Tests.Production;

/// <summary>
/// Phase 12: the API started in PRODUCTION mode (the way a real server runs it) with a small fake
/// built web app in "wwwroot". Proves: the web app and the API are one site, the web app opens without
/// login but the data does not, HTTPS/HSTS/host rules are on, and Swagger and sample data are off.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ProductionHostingTests(ApiFactory factory) : IDisposable
{
    private const string Host = "khata.example.test";
    private const string Marker = "FRONTEND-INDEX-MARKER";

    private readonly List<IDisposable> _cleanup = [];

    public void Dispose()
    {
        foreach (var item in _cleanup)
        {
            item.Dispose();
        }
    }

    /// <summary>The API in Production mode, optionally with a fake built web app, optionally with extra settings.</summary>
    private WebApplicationFactory<Program> CreateProductionFactory(
        bool withWebApp = true, IDictionary<string, string?>? extraSettings = null, Action<IServiceCollection>? services = null)
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "furniture-test-wwwroot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(webRoot, "assets"));
        if (withWebApp)
        {
            File.WriteAllText(Path.Combine(webRoot, "index.html"),
                $"<!doctype html><html><body><div id=\"root\">{Marker}</div></body></html>");
            File.WriteAllText(Path.Combine(webRoot, "assets", "app-abc123.js"), "console.log('app');");
            File.WriteAllText(Path.Combine(webRoot, "favicon.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");
        }
        _cleanup.Add(new TempFolder(webRoot));

        var production = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseWebRoot(webRoot);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["AllowedHosts"] = Host,
                    ["HTTPS_PORT"] = "443"
                };
                foreach (var (key, value) in extraSettings ?? new Dictionary<string, string?>())
                {
                    settings[key] = value;
                }
                config.AddInMemoryCollection(settings);
            });
            if (services is not null)
            {
                builder.ConfigureServices(services);
            }
        });
        _cleanup.Add(production);
        return production;
    }

    private static string RawCacheControl(HttpResponseMessage response) =>
        string.Join(", ", response.Headers.GetValues("Cache-Control"));

    private static HttpClient BrowserClient(WebApplicationFactory<Program> production, string scheme = "https", string host = Host) =>
        production.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri($"{scheme}://{host}"),
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    // ---------------------------------------------------------------- the web app is served by the API

    [Theory]
    [InlineData("/")]
    [InlineData("/login")]
    [InlineData("/customers")]
    [InlineData("/customers/3f2a1b00-0000-0000-0000-000000000000/ledger")]
    public async Task Page_urls_open_the_web_app_without_logging_in(string path)
    {
        var client = BrowserClient(CreateProductionFactory());

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(Marker, await response.Content.ReadAsStringAsync());
        // The page itself must always be re-checked, so a new release shows up at once.
        Assert.Equal("no-cache", RawCacheControl(response));
    }

    [Fact]
    public async Task The_web_app_pages_carry_the_strict_content_security_policy_and_protective_headers()
    {
        var client = BrowserClient(CreateProductionFactory());

        var response = await client.GetAsync("/customers");

        var csp = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Equal(SecurityHeadersMiddleware.PageContentSecurityPolicy, csp);
        Assert.Contains("script-src 'self'", csp);
        Assert.DoesNotContain("unsafe-inline", csp);
        Assert.DoesNotContain("unsafe-eval", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.False(response.Headers.Contains("Server"));
    }

    [Fact]
    public async Task Hashed_asset_files_are_cached_for_a_year_and_other_files_are_rechecked()
    {
        var client = BrowserClient(CreateProductionFactory());

        var asset = await client.GetAsync("/assets/app-abc123.js");
        var favicon = await client.GetAsync("/favicon.svg");

        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", RawCacheControl(asset));
        Assert.Equal("console.log('app');", await asset.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, favicon.StatusCode);
        Assert.Equal("no-cache", RawCacheControl(favicon));
    }

    [Fact]
    public async Task A_missing_file_is_not_answered_with_the_web_app_page()
    {
        var client = BrowserClient(CreateProductionFactory());

        var response = await client.GetAsync("/assets/does-not-exist.js");

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(Marker, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Only_GET_opens_pages_so_a_POST_to_a_page_url_is_not_the_web_app()
    {
        var client = BrowserClient(CreateProductionFactory());

        var response = await client.PostAsync("/customers", new StringContent("{}"));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(Marker, await response.Content.ReadAsStringAsync());
    }

    // ---------------------------------------------------------------- the API is still the API (and still protected)

    [Fact]
    public async Task Api_urls_never_return_the_web_app_and_data_still_needs_login()
    {
        var client = BrowserClient(CreateProductionFactory());

        var customers = await client.GetAsync("/api/v1/customers");
        var unknown = await client.GetAsync("/api/v1/does-not-exist");

        foreach (var response in new[] { customers, unknown })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.DoesNotContain(Marker, await response.Content.ReadAsStringAsync());
            // /api answers get the locked-down API policy and are never cached.
            Assert.Equal("default-src 'none'; frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
            Assert.True(response.Headers.CacheControl!.NoStore);
        }
    }

    [Fact]
    public async Task Login_and_data_work_end_to_end_in_production_mode_with_the_secure_refresh_cookie()
    {
        var production = CreateProductionFactory();
        var user = await factory.CreateUserAsync(Roles.Admin);
        var client = BrowserClient(production);

        var login = await client.PostLoginAsync(user.UserName, user.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = login.GetRefreshSetCookieHeader();
        Assert.NotNull(cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/v1/auth", cookie, StringComparison.OrdinalIgnoreCase);

        var session = (await login.Content.ReadFromJsonAsync<Furniture.Application.DTOs.Auth.LoginResponse>())!;
        client.DefaultRequestHeaders.Authorization = new("Bearer", session.AccessToken);
        var customers = await client.GetAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.OK, customers.StatusCode);
        Assert.Equal("application/json", customers.Content.Headers.ContentType?.MediaType);

        // The web app is still served to the same browser, and "refresh" works through the cookie.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/customers")).StatusCode);
        var refresh = await client.PostWithCsrfAsync("/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
    }

    [Fact]
    public async Task Health_works_in_production()
    {
        var client = BrowserClient(CreateProductionFactory());

        var response = await client.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", (await response.Content.ReadFromJsonAsync<HealthResponse>())!.Status);
    }

    [Fact]
    public async Task Swagger_is_not_available_in_production()
    {
        var client = BrowserClient(CreateProductionFactory());

        foreach (var path in new[] { "/swagger/v1/swagger.json", "/swagger/index.html", "/swagger" })
        {
            var response = await client.GetAsync(path);
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain("openapi", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Without_a_built_web_app_the_server_is_API_only_and_pages_need_login()
    {
        var client = BrowserClient(CreateProductionFactory(withWebApp: false));

        var response = await client.GetAsync("/customers");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(Marker, await response.Content.ReadAsStringAsync());
    }

    // ---------------------------------------------------------------- HTTPS and host rules

    [Fact]
    public async Task Plain_http_is_redirected_to_https_for_pages_and_the_api()
    {
        var client = BrowserClient(CreateProductionFactory(), scheme: "http");

        foreach (var path in new[] { "/", "/customers", "/api/v1/health", "/api/v1/customers" })
        {
            var response = await client.GetAsync(path);

            Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
            Assert.Equal($"https://{Host}{path}", response.Headers.Location?.ToString());
        }
    }

    [Fact]
    public async Task Https_responses_tell_the_browser_to_always_use_https_HSTS()
    {
        var client = BrowserClient(CreateProductionFactory());

        foreach (var path in new[] { "/", "/api/v1/health" })
        {
            var response = await client.GetAsync(path);

            var hsts = response.Headers.GetValues("Strict-Transport-Security").Single();
            Assert.Contains("max-age=", hsts);
        }
    }

    [Fact]
    public async Task A_request_for_any_other_website_name_is_refused()
    {
        var client = BrowserClient(CreateProductionFactory(), host: "evil.example.test");

        var page = await client.GetAsync("/");
        var api = await client.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, api.StatusCode);
    }

    [Fact]
    public async Task Cross_origin_requests_are_not_allowed_because_CORS_is_off()
    {
        var client = BrowserClient(CreateProductionFactory());
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/health");
        request.Headers.Add("Origin", "https://evil.example.test");

        var response = await client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));

        var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/v1/customers");
        preflight.Headers.Add("Origin", "https://evil.example.test");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        var preflightResponse = await client.SendAsync(preflight);
        Assert.False(preflightResponse.Headers.Contains("Access-Control-Allow-Origin"));
    }

    // ---------------------------------------------------------------- real client IP behind a proxy (optional)

    private sealed class FakeRemoteIp(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = address;
                return nextMiddleware();
            });
            next(app);
        };
    }

    /// <summary>Logs in through a "proxy" at <paramref name="proxyAddress"/> that says the visitor is 198.51.100.7.</summary>
    private async Task<string?> LoggedClientIpAsync(string proxyAddress, bool forwardedHeadersOn)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ForwardedHeaders:Enabled"] = forwardedHeadersOn ? "true" : "false",
            ["ForwardedHeaders:KnownProxies:0"] = "203.0.113.10"
        };
        var production = CreateProductionFactory(extraSettings: settings,
            services: s => s.AddTransient<IStartupFilter>(_ => new FakeRemoteIp(IPAddress.Parse(proxyAddress))));
        var user = await factory.CreateUserAsync();
        var client = BrowserClient(production);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new Furniture.Application.DTOs.Auth.LoginRequest(user.UserName, user.Password, user.TenantCode))
        };
        request.Headers.Add("X-Forwarded-For", "198.51.100.7");
        request.Headers.Add("X-Forwarded-Proto", "https");
        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            return await db.RefreshTokens.Where(t => t.UserId == user.Id).Select(t => t.CreatedByIp).SingleAsync();
        }
    }

    [Fact]
    public async Task Behind_a_trusted_proxy_the_real_visitor_address_is_used()
    {
        Assert.Equal("198.51.100.7", await LoggedClientIpAsync("203.0.113.10", forwardedHeadersOn: true));
    }

    [Fact]
    public async Task A_visitor_cannot_fake_their_address_because_only_known_proxies_are_believed()
    {
        // The request comes from 198.51.100.99, which is NOT a configured proxy, so the header is ignored.
        Assert.Equal("198.51.100.99", await LoggedClientIpAsync("198.51.100.99", forwardedHeadersOn: true));
    }

    [Fact]
    public async Task Forwarded_headers_are_ignored_when_the_feature_is_off()
    {
        Assert.Equal("203.0.113.10", await LoggedClientIpAsync("203.0.113.10", forwardedHeadersOn: false));
    }

    private sealed class TempFolder(string path) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (IOException)
            {
                // A temp folder that cannot be deleted right now is harmless.
            }
        }
    }
}
