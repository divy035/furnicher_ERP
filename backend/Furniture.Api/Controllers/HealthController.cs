using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Furniture.Api.Controllers;

/// <summary>
/// Reports whether the API (and, from Phase 1, its database) is working.
/// </summary>
[ApiController]
[Route("api/v1/health")]
[AllowAnonymous] // Monitoring tools must reach this without logging in. It exposes no business data.
public sealed class HealthController(HealthCheckService healthCheckService) : ControllerBase
{
    /// <summary>Returns "Healthy" when every registered health check passes.</summary>
    /// <response code="200">The API is healthy.</response>
    /// <response code="503">One or more checks failed.</response>
    [HttpGet]
    [ProducesResponseType(typeof(HealthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(HealthResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var report = await healthCheckService.CheckHealthAsync(cancellationToken);

        // Only the overall status is returned; failure details stay in server logs.
        var body = new HealthResponse(report.Status.ToString(), DateTime.UtcNow);

        return report.Status == HealthStatus.Healthy
            ? Ok(body)
            : StatusCode(StatusCodes.Status503ServiceUnavailable, body);
    }
}

/// <summary>Health check result.</summary>
/// <param name="Status">Healthy, Degraded or Unhealthy.</param>
/// <param name="CheckedAtUtc">When the check ran (UTC).</param>
public sealed record HealthResponse(string Status, DateTime CheckedAtUtc);
