using System.Net;
using System.Net.Http.Json;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Furniture.Tests.Auth;

/// <summary>Anonymous access, role restrictions and "no public registration".</summary>
[Collection(DatabaseCollection.Name)]
public sealed class AuthorizationTests(ApiFactory factory)
{
    [Theory]
    [InlineData("GET", "/api/v1/auth/me")]
    [InlineData("GET", "/api/v1/users")]
    [InlineData("POST", "/api/v1/users")]
    [InlineData("POST", "/api/v1/auth/change-password")]
    public async Task Anonymous_requests_to_protected_endpoints_get_401(string method, string url)
    {
        var client = factory.CreateBrowserClient();

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? JsonContent.Create(new { }) : null
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Public_registration_does_not_exist()
    {
        var body = new { userName = "stranger", password = "Stranger-Passw0rd" };

        // A stranger is turned away before routing reveals anything...
        var anonymous = await factory.CreateBrowserClient().PostAsJsonAsync("/api/v1/auth/register", body);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        // ...and even for a logged-in user the endpoint simply does not exist.
        var loggedIn = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync(Roles.Admin));
        Assert.Equal(HttpStatusCode.NotFound, (await loggedIn.PostAsJsonAsync("/api/v1/auth/register", body)).StatusCode);
    }

    [Fact]
    public void Only_health_login_refresh_and_logout_allow_anonymous_access()
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();

        var anonymous = endpoints
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(e => e.RoutePattern.RawText!.TrimStart('/'))
            .OrderBy(p => p)
            .ToList();

        Assert.Equal(
            ["api/v1/auth/login", "api/v1/auth/logout", "api/v1/auth/refresh", "api/v1/health"],
            anonymous);
    }

    [Fact]
    public async Task Staff_cannot_use_admin_only_user_management()
    {
        var staff = await factory.CreateUserAsync(Roles.Staff);
        var client = await factory.CreateAuthorizedClientAsync(staff);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/v1/users")).StatusCode);
        var create = await client.PostAsJsonAsync("/api/v1/users",
            new CreateUserRequest("sneaky" + Guid.NewGuid().ToString("N")[..6], "Sneaky", null, "Sneaky-Passw0rd", Roles.Admin));
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Admin_can_use_user_management()
    {
        var admin = await factory.CreateUserAsync(Roles.Admin);
        var client = await factory.CreateAuthorizedClientAsync(admin);

        var list = await client.GetFromJsonAsync<List<UserResponse>>("/api/v1/users");

        Assert.Contains(list!, u => u.Id == admin.Id && u.Role == Roles.Admin);
    }

    [Fact]
    public async Task Deactivating_a_user_invalidates_their_current_access_token_immediately()
    {
        var staff = await factory.CreateUserAsync();
        var client = await factory.CreateAuthorizedClientAsync(staff);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserAdminService>().DeactivateAsync(staff.Id, default);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Role_change_takes_effect_on_next_login_and_old_token_stops_working()
    {
        var admin = await factory.CreateUserAsync(Roles.Admin);
        var staff = await factory.CreateUserAsync(Roles.Staff);
        var adminClient = await factory.CreateAuthorizedClientAsync(admin);
        var staffClient = await factory.CreateAuthorizedClientAsync(staff);

        var promote = await adminClient.PutAsJsonAsync($"/api/v1/users/{staff.Id}",
            new UpdateUserRequest("Promoted", null, Roles.Admin));
        Assert.Equal(HttpStatusCode.OK, promote.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await staffClient.GetAsync("/api/v1/users")).StatusCode);
        var newClient = await factory.CreateAuthorizedClientAsync(staff);
        Assert.Equal(HttpStatusCode.OK, (await newClient.GetAsync("/api/v1/users")).StatusCode);
    }
}
