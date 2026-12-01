using Furniture.Application.Common;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Furniture.Api.Controllers;

/// <summary>
/// User management (Settings → Users). ADMIN ONLY — enforced here on the server,
/// not just by hiding buttons in the UI. Users are deactivated, never deleted.
/// </summary>
[ApiController]
[Route("api/v1/users")]
[Authorize(Policy = Policies.AdminOnly)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class UsersController(IUserAdminService users) : ControllerBase
{
    /// <summary>List all users.</summary>
    [HttpGet]
    public Task<IReadOnlyList<UserResponse>> List(CancellationToken cancellationToken) =>
        users.ListAsync(cancellationToken);

    /// <summary>Get one user.</summary>
    /// <response code="404">User not found.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<UserResponse> Get(Guid id, CancellationToken cancellationToken) =>
        users.GetAsync(id, cancellationToken);

    /// <summary>Create a user with role Admin or Staff.</summary>
    /// <response code="201">Created.</response>
    /// <response code="400">Invalid input or weak password.</response>
    /// <response code="409">User name already taken.</response>
    [HttpPost]
    [EnableRateLimiting(Extensions.RateLimitSettings.SensitivePolicy)]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var created = await users.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Update name, email and role. A role change signs the user out everywhere.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<UserResponse> Update(Guid id, UpdateUserRequest request, CancellationToken cancellationToken) =>
        users.UpdateAsync(id, request, cancellationToken);

    /// <summary>Deactivate a user: they can no longer log in and are signed out immediately.</summary>
    /// <response code="400">Trying to deactivate yourself or the last active Admin.</response>
    [HttpPost("{id:guid}/deactivate")]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<UserResponse> Deactivate(Guid id, CancellationToken cancellationToken) =>
        users.DeactivateAsync(id, cancellationToken);

    /// <summary>Re-activate a user.</summary>
    [HttpPost("{id:guid}/activate")]
    [ProducesResponseType(typeof(UserResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<UserResponse> Activate(Guid id, CancellationToken cancellationToken) =>
        users.ActivateAsync(id, cancellationToken);

    /// <summary>Set a new password for a user (e.g. they forgot it). Unlocks the account and signs them out everywhere.</summary>
    /// <response code="204">Password reset.</response>
    [HttpPost("{id:guid}/reset-password")]
    [EnableRateLimiting(Extensions.RateLimitSettings.SensitivePolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResetPassword(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await users.ResetPasswordAsync(id, request, cancellationToken);
        return NoContent();
    }
}
