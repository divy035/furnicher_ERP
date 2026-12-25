using System.Net.Http.Headers;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Auth;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Furniture.Tests.Infrastructure;

public sealed record TestUser(Guid Id, string UserName, string Password, string Role,
    string? TenantCode = ApiFactory.TestTenantCode);

public static class AuthTestHelpers
{
    public const string DefaultPassword = "Test-Passw0rd-123";

    /// <summary>Creates a user directly through the service (as if an Admin created it).</summary>
    public static async Task<TestUser> CreateUserAsync(this ApiFactory factory, string role = Roles.Staff,
        string password = DefaultPassword, Guid? tenantId = null, string tenantCode = ApiFactory.TestTenantCode)
    {
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(tenantId ?? factory.TestTenantId, tenantCode);
        var users = scope.ServiceProvider.GetRequiredService<IUserAdminService>();
        var userName = "u" + Guid.NewGuid().ToString("N")[..12];
        var created = await users.CreateAsync(
            new CreateUserRequest(userName, "Test " + role, null, password, role), CancellationToken.None);
        return new TestUser(created.Id, userName, password, role, tenantCode);
    }

    /// <summary>
    /// An HTTPS client (so the Secure refresh cookie is accepted) that remembers cookies like a browser.
    /// </summary>
    public static HttpClient CreateBrowserClient(this ApiFactory factory, bool handleCookies = true) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = handleCookies,
            AllowAutoRedirect = false
        });

    public static Task<HttpResponseMessage> PostLoginAsync(this HttpClient client, string userName, string password,
        string? tenantCode = ApiFactory.TestTenantCode) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password, tenantCode));

    public static async Task<LoginResponse> LoginAsync(this HttpClient client, TestUser user)
    {
        var response = await client.PostLoginAsync(user.UserName, user.Password, user.TenantCode);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginResponse>())!;
    }

    /// <summary>Logs in and returns a client that sends the access token on every request.</summary>
    public static async Task<HttpClient> CreateAuthorizedClientAsync(this ApiFactory factory, TestUser user)
    {
        var client = factory.CreateBrowserClient();
        var login = await client.LoginAsync(user);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }

    public static Task<HttpResponseMessage> PostWithCsrfAsync(this HttpClient client, string url)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Add("X-CSRF", "1");
        return client.SendAsync(request);
    }

    /// <summary>The raw value of the refresh cookie from a Set-Cookie response header.</summary>
    public static string? GetRefreshCookieValue(this HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.Select(v => v.Split(';')[0])
                .Where(v => v.StartsWith("fb_refresh=", StringComparison.Ordinal))
                .Select(v => v["fb_refresh=".Length..])
                .FirstOrDefault(v => v.Length > 0)
            : null;

    public static string? GetRefreshSetCookieHeader(this HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith("fb_refresh=", StringComparison.Ordinal))
            : null;
}
