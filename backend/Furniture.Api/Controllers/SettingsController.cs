using Furniture.Application.Common;
using Furniture.Application.DTOs.Settings;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// Business details printed on quotations (name, owner, mobile, tagline, address, GSTIN).
/// Any logged-in user can read them (needed to print); only an Admin can change them.
/// </summary>
[ApiController]
[Route("api/v1/settings")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class SettingsController(IBusinessProfileService profile) : ControllerBase
{
    /// <summary>Get the business details.</summary>
    [HttpGet("business")]
    [ProducesResponseType(typeof(BusinessProfileResponse), StatusCodes.Status200OK)]
    public Task<BusinessProfileResponse> Get(CancellationToken cancellationToken) => profile.GetAsync(cancellationToken);

    /// <summary>Change the business details (Admin only).</summary>
    /// <response code="400">Invalid input. Nothing is changed.</response>
    [HttpPut("business")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(BusinessProfileResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<BusinessProfileResponse> Update(UpdateBusinessProfileRequest request, CancellationToken cancellationToken) =>
        profile.UpdateAsync(request, cancellationToken);
}
