using System.Net;
using System.Net.Http.Json;
using Furniture.Api.Controllers;
using Furniture.Tests.Infrastructure;

namespace Furniture.Tests.Foundation;

/// <summary>
/// Phase 0 acceptance checks (now including the database health check from Phase 1):
/// the API starts, health works, Swagger loads in Development, errors are safe.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class HealthEndpointTests(ApiFactory factory)
{
    [Fact]
    public async Task Health_endpoint_returns_healthy_including_database()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("Healthy", body.Status);
    }

    [Fact]
    public async Task Swagger_document_loads_in_development()
    {
        var client = factory.CreateClient();

        var response = await client.GetAsync("/swagger/v1/swagger.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.Contains("/api/v1/health", json);
        // Every business API is described, so Swagger can show (and try) all of them.
        foreach (var path in new[] { "/api/v1/customers", "/api/v1/items", "/api/v1/item-categories", "/api/v1/sales", "/api/v1/payments" })
        {
            Assert.Contains(path, json);
        }
    }

    [Fact]
    public async Task Unknown_route_returns_401_to_anonymous_callers()
    {
        // The "login required" fallback policy also covers URLs that don't exist,
        // so anonymous callers cannot probe which routes exist.
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/v1/does-not-exist");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Unknown_route_returns_404_problem_details_to_logged_in_users()
    {
        var client = await factory.CreateAuthorizedClientAsync(await factory.CreateUserAsync());

        var response = await client.GetAsync("/api/v1/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
