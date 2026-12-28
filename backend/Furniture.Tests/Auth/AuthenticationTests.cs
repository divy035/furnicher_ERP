using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Auth;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Furniture.Tests.Auth;

/// <summary>Login, lockout, password hashing, refresh-token rotation, logout, password change.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class AuthenticationTests(ApiFactory factory)
{
    [Fact]
    public async Task Passwords_are_stored_only_as_identity_hashes()
    {
        var user = await factory.CreateUserAsync();

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var hash = await db.Users.Where(u => u.Id == user.Id).Select(u => u.PasswordHash).SingleAsync();
            Assert.NotNull(hash);
            Assert.DoesNotContain(user.Password, hash);
            // Identity v3 format marker (PBKDF2 with HMAC-SHA512, random salt).
            Assert.Equal(0x01, Convert.FromBase64String(hash)[0]);
        }
    }

    [Fact]
    public async Task Valid_login_returns_access_token_and_a_secure_httponly_refresh_cookie()
    {
        var user = await factory.CreateUserAsync(Roles.Admin);
        var client = factory.CreateBrowserClient();

        var response = await client.PostLoginAsync(user.UserName, user.Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LoginResponse>();
        Assert.False(string.IsNullOrEmpty(body!.AccessToken));
        Assert.Equal(user.UserName, body.User.UserName);
        Assert.Equal([Roles.Admin], body.User.Roles);
        Assert.InRange(body.AccessTokenExpiresAtUtc, DateTime.UtcNow.AddMinutes(14), DateTime.UtcNow.AddMinutes(16));

        var cookie = response.GetRefreshSetCookieHeader()?.ToLowerInvariant();
        Assert.NotNull(cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);
        Assert.Contains("path=/api/v1/auth", cookie);

        // The refresh token must NOT be in the response body.
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(response.GetRefreshCookieValue()!, json);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_user_get_the_same_safe_401()
    {
        var user = await factory.CreateUserAsync();
        var client = factory.CreateBrowserClient();

        var wrongPassword = await client.PostLoginAsync(user.UserName, "Wrong-Passw0rd-1");
        var unknownUser = await client.PostLoginAsync("no-such-user-" + Guid.NewGuid().ToString("N")[..6], "Wrong-Passw0rd-1");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        var p1 = await wrongPassword.Content.ReadFromJsonAsync<ProblemDetails>();
        var p2 = await unknownUser.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.Equal(p1!.Detail, p2!.Detail);
        Assert.Null(wrongPassword.GetRefreshCookieValue());
    }

    [Fact]
    public async Task Empty_login_fields_are_rejected_with_validation_errors()
    {
        var client = factory.CreateBrowserClient();

        var response = await client.PostLoginAsync("", "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("userName", problem!.Errors.Keys);
        Assert.Contains("password", problem.Errors.Keys);
    }

    [Fact]
    public async Task Account_locks_after_five_wrong_passwords()
    {
        var user = await factory.CreateUserAsync();
        var client = factory.CreateBrowserClient();

        for (var i = 0; i < 5; i++)
        {
            await client.PostLoginAsync(user.UserName, "Wrong-Passw0rd-1");
        }
        var correctPasswordWhileLocked = await client.PostLoginAsync(user.UserName, user.Password);

        Assert.Equal(HttpStatusCode.Unauthorized, correctPasswordWhileLocked.StatusCode);
    }

    [Fact]
    public async Task With_lockout_switched_off_many_wrong_passwords_never_block_the_account()
    {
        // AccountLockout:Enabled = false is what appsettings.Development.json uses on the developer's computer.
        using var noLockout = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["AccountLockout:Enabled"] = "false" })));
        var user = await factory.CreateUserAsync();
        var client = noLockout.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });

        HttpResponseMessage wrong = null!;
        for (var i = 0; i < 12; i++)
        {
            wrong = await client.PostLoginAsync(user.UserName, "Wrong-Passw0rd-1");
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode); // still refused, of course
        }
        var problem = await wrong.Content.ReadFromJsonAsync<ProblemDetails>();
        Assert.DoesNotContain("locked", problem!.Detail);

        var correct = await client.PostLoginAsync(user.UserName, user.Password);
        Assert.Equal(HttpStatusCode.OK, correct.StatusCode);
    }

    [Fact]
    public async Task Deactivated_user_cannot_log_in()
    {
        var user = await factory.CreateUserAsync();
        using (var scope = factory.CreateTenantScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserAdminService>().DeactivateAsync(user.Id, default);
        }

        var response = await factory.CreateBrowserClient().PostLoginAsync(user.UserName, user.Password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_returns_the_logged_in_user()
    {
        var user = await factory.CreateUserAsync();
        var client = await factory.CreateAuthorizedClientAsync(user);

        var me = await client.GetFromJsonAsync<UserSummary>("/api/v1/auth/me");

        Assert.Equal(user.Id, me!.Id);
        Assert.Equal([Roles.Staff], me.Roles);
    }

    [Fact]
    public async Task Tampered_or_garbage_tokens_are_rejected()
    {
        var user = await factory.CreateUserAsync();
        var login = await factory.CreateBrowserClient().LoginAsync(user);
        var client = factory.CreateBrowserClient();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken[..^4] + "AAAA");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "not-a-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_reuse_of_an_old_token_revokes_the_whole_session()
    {
        var user = await factory.CreateUserAsync();
        var browser = factory.CreateBrowserClient();
        var login = await browser.PostLoginAsync(user.UserName, user.Password);
        var firstRefreshToken = login.GetRefreshCookieValue()!;

        var refreshed = await browser.PostWithCsrfAsync("/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var secondRefreshToken = refreshed.GetRefreshCookieValue();
        Assert.NotNull(secondRefreshToken);
        Assert.NotEqual(firstRefreshToken, secondRefreshToken);

        // An attacker replays the first (already used) token...
        var attacker = factory.CreateBrowserClient(handleCookies: false);
        var replay = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        replay.Headers.Add("X-CSRF", "1");
        replay.Headers.Add("Cookie", $"fb_refresh={firstRefreshToken}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await attacker.SendAsync(replay)).StatusCode);

        // ...so the legitimate session is revoked too and must log in again.
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostWithCsrfAsync("/api/v1/auth/refresh")).StatusCode);
    }

    [Fact]
    public async Task Refresh_and_logout_require_the_csrf_header()
    {
        var user = await factory.CreateUserAsync();
        var browser = factory.CreateBrowserClient();
        await browser.LoginAsync(user);

        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/api/v1/auth/refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.PostAsync("/api/v1/auth/logout", null)).StatusCode);
    }

    [Fact]
    public async Task Refresh_without_a_cookie_is_rejected()
    {
        var response = await factory.CreateBrowserClient().PostWithCsrfAsync("/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var user = await factory.CreateUserAsync();
        var browser = factory.CreateBrowserClient();
        var login = await browser.PostLoginAsync(user.UserName, user.Password);
        var refreshToken = login.GetRefreshCookieValue()!;

        Assert.Equal(HttpStatusCode.NoContent, (await browser.PostWithCsrfAsync("/api/v1/auth/logout")).StatusCode);

        var other = factory.CreateBrowserClient(handleCookies: false);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        request.Headers.Add("X-CSRF", "1");
        request.Headers.Add("Cookie", $"fb_refresh={refreshToken}");
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Changing_password_signs_out_old_sessions_and_new_password_works()
    {
        var user = await factory.CreateUserAsync();
        var client = await factory.CreateAuthorizedClientAsync(user);
        const string newPassword = "Brand-New-Passw0rd";

        var change = await client.PostAsJsonAsync("/api/v1/auth/change-password",
            new ChangePasswordRequest(user.Password, newPassword));
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);

        // The old access token stops working immediately (security stamp changed).
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);

        var fresh = factory.CreateBrowserClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await fresh.PostLoginAsync(user.UserName, user.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await fresh.PostLoginAsync(user.UserName, newPassword)).StatusCode);
    }

    [Fact]
    public async Task Changing_password_with_wrong_current_password_is_rejected()
    {
        var user = await factory.CreateUserAsync();
        var client = await factory.CreateAuthorizedClientAsync(user);

        var change = await client.PostAsJsonAsync("/api/v1/auth/change-password",
            new ChangePasswordRequest("Not-My-Passw0rd", "Brand-New-Passw0rd"));

        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
        var problem = await change.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("currentPassword", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Initial_admin_setup_is_refused_once_an_admin_exists()
    {
        await factory.CreateUserAsync(Roles.Admin);

        using var scope = factory.CreateTenantScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserAdminService>();

        await Assert.ThrowsAsync<ConflictException>(() => users.CreateInitialAdminAsync(
            new CreateUserRequest("second-owner", "Second Owner", null, AuthTestHelpers.DefaultPassword, Roles.Admin),
            default));
    }
}
