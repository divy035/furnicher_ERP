using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Auth;
using Furniture.Application.DTOs.Users;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Furniture.Tests.Auth;

/// <summary>Audit trail, "no secrets in logs", and login rate limiting.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class AuditAndSecretsTests(ApiFactory factory)
{
    [Fact]
    public async Task Login_success_and_failure_are_audited()
    {
        var user = await factory.CreateUserAsync();
        var client = factory.CreateBrowserClient();

        await client.PostLoginAsync(user.UserName, "Wrong-Passw0rd-1");
        await client.PostLoginAsync(user.UserName, user.Password);

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            // EntityId = the user the event is about (UserId = who performed it).
            var actions = await db.AuditLogs.Where(a => a.EntityType == "User" && a.EntityId == user.Id.ToString())
                .Select(a => a.Action).ToListAsync();
            Assert.Contains("User.Created", actions);
            Assert.Contains("Auth.LoginFailed", actions);
            Assert.Contains("Auth.LoginSucceeded", actions);
        }
    }

    [Fact]
    public async Task Passwords_and_tokens_never_appear_in_logs_or_audit_records()
    {
        var admin = await factory.CreateUserAsync(Roles.Admin);
        var staff = await factory.CreateUserAsync();
        const string changedPassword = "Changed-Passw0rd-77";
        const string resetPassword = "ResetBy-Admin-88";
        const string newUserPassword = "NewUser-Passw0rd-55";
        var secrets = new List<string> { admin.Password, staff.Password, changedPassword, resetPassword, newUserPassword };

        // Exercise every flow that handles a secret.
        var browser = factory.CreateBrowserClient();
        var login = await browser.PostLoginAsync(staff.UserName, staff.Password);
        secrets.Add((await login.Content.ReadFromJsonAsync<LoginResponse>())!.AccessToken);
        secrets.Add(login.GetRefreshCookieValue()!);
        var refreshed = await browser.PostWithCsrfAsync("/api/v1/auth/refresh");
        var refreshedBody = (await refreshed.Content.ReadFromJsonAsync<LoginResponse>())!;
        secrets.Add(refreshedBody.AccessToken);
        secrets.Add(refreshed.GetRefreshCookieValue()!);
        browser.DefaultRequestHeaders.Authorization = new("Bearer", refreshedBody.AccessToken);
        await browser.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest(staff.Password, changedPassword));
        await factory.CreateBrowserClient().PostLoginAsync(staff.UserName, "Wrong-" + changedPassword);

        var adminClient = await factory.CreateAuthorizedClientAsync(admin);
        await adminClient.PostAsJsonAsync($"/api/v1/users/{staff.Id}/reset-password", new ResetPasswordRequest(resetPassword));
        await adminClient.PostAsJsonAsync("/api/v1/users",
            new CreateUserRequest("n" + Guid.NewGuid().ToString("N")[..10], "New", null, newUserPassword, Roles.Staff));
        await adminClient.PostAsync("/api/v1/auth/logout", null);

        var logText = string.Join("\n", factory.LogCapture.Messages);
        string auditText;
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            auditText = string.Join("\n", await db.AuditLogs
                .Select(a => a.Action + " " + a.UserName + " " + a.Details).ToListAsync());
        }

        foreach (var secret in secrets)
        {
            Assert.DoesNotContain(secret, logText);
            Assert.DoesNotContain(secret, auditText);
        }
    }

    [Fact]
    public async Task Login_is_rate_limited_per_ip()
    {
        using var limited = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["RateLimiting:LoginPermitLimit"] = "3" })));
        var client = limited.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            statuses.Add((await client.PostLoginAsync("nobody", "Wrong-Passw0rd-1")).StatusCode);
        }

        Assert.Equal(
            [HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests],
            statuses);
    }
}
