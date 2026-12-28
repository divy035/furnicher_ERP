using Furniture.Application.Common;
using Furniture.Application.DTOs.Tenants;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// The logged-in user's OWN business logo (the business comes from the login token, never from the request),
/// so the app can show it next to the business name and on quotations. The logo is set by the Super Admin
/// with PUT /api/v1/tenants/{id}/logo.
/// </summary>
[ApiController]
[Route("api/v1/branding")]
[Authorize(Policy = Policies.AnyUser)]
public sealed class BrandingController(ITenantAdminService tenants, ITenantContext tenantContext) : ControllerBase
{
    /// <summary>My business's logo image.</summary>
    /// <response code="404">My business has no logo (or I am the Super Admin, who has no business).</response>
    [HttpGet("logo")]
    [Produces("image/png", "image/jpeg", "image/webp", "image/svg+xml", "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Logo(CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId ?? throw new NotFoundException("No business logo.");
        var logo = await tenants.GetLogoAsync(tenantId, cancellationToken) ?? throw new NotFoundException("No business logo.");
        return LogoResults.File(this, logo);
    }
}

/// <summary>Sends a stored logo with headers that make even an SVG harmless if opened directly.</summary>
internal static class LogoResults
{
    public static IActionResult File(ControllerBase controller, LogoFile logo)
    {
        var headers = controller.Response.Headers;
        // An SVG opened on its own could run script: forbid everything (sandbox) except inline styles.
        headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; sandbox";
        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = "private, no-cache";
        return controller.File(logo.Data, logo.ContentType);
    }
}
