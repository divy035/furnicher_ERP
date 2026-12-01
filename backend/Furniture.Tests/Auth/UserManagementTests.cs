using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Furniture.Tests.Auth;

/// <summary>Admin user-management rules and validation.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class UserManagementTests(ApiFactory factory)
{
    private async Task<HttpClient> AdminClientAsync() =>
        await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));

    private static CreateUserRequest NewUser(string password = "Good-Passw0rd-1", string role = Roles.Staff) =>
        new("staff" + Guid.NewGuid().ToString("N")[..8], "New Staff", "staff@example.com", password, role);

    [Fact]
    public async Task Admin_creates_a_user_who_can_then_log_in()
    {
        var client = await AdminClientAsync();
        var request = NewUser();

        var response = await client.PostAsJsonAsync("/api/v1/users", request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<UserResponse>();
        Assert.Equal(Roles.Staff, created!.Role);
        Assert.True(created.IsActive);
        var login = await factory.CreateBrowserClient().PostLoginAsync(request.UserName, request.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Theory]
    [InlineData("short1A")]          // too short
    [InlineData("alllowercase123")]  // no uppercase
    [InlineData("NoDigitsHereAtAll")] // no digit
    public async Task Weak_passwords_are_rejected(string password)
    {
        var client = await AdminClientAsync();

        var response = await client.PostAsJsonAsync("/api/v1/users", NewUser(password));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("password", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Identity_password_rules_are_also_enforced_and_reported_as_field_errors()
    {
        var client = await AdminClientAsync();

        // Passes length/upper/lower/digit, but has only 3 distinct characters (Identity requires 4).
        var response = await client.PostAsJsonAsync("/api/v1/users", NewUser("Aaaaaaaaa1"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains("password", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Invalid_role_and_bad_user_name_are_rejected()
    {
        var client = await AdminClientAsync();

        var badRole = await client.PostAsJsonAsync("/api/v1/users", NewUser(role: "SuperUser"));
        var badName = await client.PostAsJsonAsync("/api/v1/users", NewUser() with { UserName = "has spaces!" });

        Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badName.StatusCode);
    }

    [Fact]
    public async Task Duplicate_user_name_is_rejected_with_409()
    {
        var client = await AdminClientAsync();
        var request = NewUser();
        await client.PostAsJsonAsync("/api/v1/users", request);

        var duplicate = await client.PostAsJsonAsync("/api/v1/users", request with { UserName = request.UserName.ToUpperInvariant() });

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task Admin_cannot_deactivate_themselves()
    {
        var admin = await factory.CreateUserAsync(Roles.Admin);
        var client = await factory.CreateAuthorizedClientAsync(admin);

        var response = await client.PostAsync($"/api/v1/users/{admin.Id}/deactivate", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_last_active_admin_cannot_be_deactivated_or_demoted()
    {
        var lastAdmin = await factory.CreateUserAsync(Roles.Admin);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserAdminService>();

        // Temporarily deactivate every other admin so lastAdmin really is the last one.
        var others = (await users.ListAsync(default))
            .Where(u => u.Role == Roles.Admin && u.IsActive && u.Id != lastAdmin.Id).ToList();
        foreach (var other in others)
        {
            await users.DeactivateAsync(other.Id, default);
        }

        try
        {
            await Assert.ThrowsAsync<BusinessRuleException>(() => users.DeactivateAsync(lastAdmin.Id, default));
            await Assert.ThrowsAsync<BusinessRuleException>(() =>
                users.UpdateAsync(lastAdmin.Id, new UpdateUserRequest("Demoted", null, Roles.Staff), default));
        }
        finally
        {
            foreach (var other in others)
            {
                await users.ActivateAsync(other.Id, default);
            }
        }
    }

    [Fact]
    public async Task Admin_password_reset_unlocks_and_lets_the_user_log_in_with_the_new_password()
    {
        var staff = await factory.CreateUserAsync();
        var browser = factory.CreateBrowserClient();
        for (var i = 0; i < 5; i++)
        {
            await browser.PostLoginAsync(staff.UserName, "Wrong-Passw0rd-1"); // lock the account
        }

        var adminClient = await AdminClientAsync();
        var reset = await adminClient.PostAsJsonAsync($"/api/v1/users/{staff.Id}/reset-password",
            new ResetPasswordRequest("Reset-Passw0rd-99"));

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await browser.PostLoginAsync(staff.UserName, "Reset-Passw0rd-99")).StatusCode);
    }

    [Fact]
    public async Task Weak_reset_password_is_rejected_and_old_password_still_works()
    {
        var staff = await factory.CreateUserAsync();
        var adminClient = await AdminClientAsync();

        var reset = await adminClient.PostAsJsonAsync($"/api/v1/users/{staff.Id}/reset-password",
            new ResetPasswordRequest("Aaaaaaaaa1"));

        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await factory.CreateBrowserClient().PostLoginAsync(staff.UserName, staff.Password)).StatusCode);
    }

    [Fact]
    public async Task Unknown_user_id_returns_404()
    {
        var client = await AdminClientAsync();

        var response = await client.GetAsync($"/api/v1/users/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
