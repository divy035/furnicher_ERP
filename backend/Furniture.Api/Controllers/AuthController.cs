using Furniture.Api.Extensions;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Auth;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Furniture.Api.Controllers;

/// <summary>
/// Login, token refresh, logout and the current user's own account.
/// There is NO registration endpoint: only an Admin can create users.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
public sealed class AuthController(
    IAuthService authService,
    ICurrentUser currentUser,
    IOptions<AuthCookieSettings> cookieOptions,
    IOptions<Furniture.Infrastructure.Identity.AccountLockoutSettings> lockoutOptions) : ControllerBase
{
    /// <summary>Header that refresh/logout requests must include (CSRF protection for the cookie).</summary>
    public const string CsrfHeaderName = "X-CSRF";

    /// <summary>
    /// Log in with user name and password. Returns a short-lived access token in the body and
    /// sets the refresh token as an HttpOnly cookie. Rate limited per IP; 5 wrong passwords lock
    /// the account for 15 minutes.
    /// </summary>
    /// <response code="200">Logged in.</response>
    /// <response code="401">Wrong user name or password, account locked, or account deactivated (same message for all).</response>
    /// <response code="429">Too many attempts from this IP address.</response>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitSettings.LoginPolicy)]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var session = await authService.LoginAsync(request, cancellationToken);
        if (session is null)
        {
            var lockout = lockoutOptions.Value;
            return Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Login failed",
                detail: lockout.Enabled
                    ? $"Invalid user name or password. After {lockout.MaxFailedAttempts} wrong attempts the account is locked for {lockout.LockoutMinutes} minutes."
                    : "Invalid user name or password.");
        }

        return Ok(ToResponse(session));
    }

    /// <summary>
    /// Get a new access token using the refresh-token cookie. The refresh token is rotated
    /// (the old one stops working). Requires the header <c>X-CSRF: 1</c>.
    /// </summary>
    /// <response code="200">New access token issued; cookie replaced.</response>
    /// <response code="400">X-CSRF header missing.</response>
    /// <response code="401">No valid refresh token — log in again.</response>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitSettings.SensitivePolicy)]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(
        [FromHeader(Name = CsrfHeaderName)] string? csrf, CancellationToken cancellationToken)
    {
        if (csrf != "1")
        {
            return MissingCsrfHeader();
        }

        var token = Request.Cookies[cookieOptions.Value.Name];
        var session = string.IsNullOrEmpty(token) ? null : await authService.RefreshAsync(token, cancellationToken);
        if (session is null)
        {
            DeleteRefreshCookie();
            return Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Session expired",
                detail: "Please log in again.");
        }

        return Ok(ToResponse(session));
    }

    /// <summary>Log out: revokes the refresh token and clears the cookie. Requires the header <c>X-CSRF: 1</c>.</summary>
    /// <response code="204">Logged out.</response>
    [HttpPost("logout")]
    [AllowAnonymous] // must work even when the access token has already expired
    [EnableRateLimiting(RateLimitSettings.SensitivePolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(
        [FromHeader(Name = CsrfHeaderName)] string? csrf, CancellationToken cancellationToken)
    {
        if (csrf != "1")
        {
            return MissingCsrfHeader();
        }

        await authService.LogoutAsync(Request.Cookies[cookieOptions.Value.Name], cancellationToken);
        DeleteRefreshCookie();
        return NoContent();
    }

    /// <summary>The logged-in user's details and role.</summary>
    [HttpGet("me")]
    [Authorize(Policy = Policies.AnyUser)]
    [ProducesResponseType(typeof(UserSummary), StatusCodes.Status200OK)]
    public async Task<UserSummary> Me(CancellationToken cancellationToken) =>
        await authService.GetCurrentUserAsync(currentUser.UserId!.Value, cancellationToken);

    /// <summary>Change your own password. All your sessions are signed out; log in again with the new password.</summary>
    /// <response code="204">Password changed.</response>
    /// <response code="400">Current password wrong or new password too weak.</response>
    [HttpPost("change-password")]
    [Authorize(Policy = Policies.AnyUser)]
    [EnableRateLimiting(RateLimitSettings.SensitivePolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        await authService.ChangePasswordAsync(currentUser.UserId!.Value, request, cancellationToken);
        DeleteRefreshCookie();
        return NoContent();
    }

    private LoginResponse ToResponse(AuthSession session)
    {
        Response.Cookies.Append(cookieOptions.Value.Name, session.RefreshToken, new CookieOptions
        {
            HttpOnly = true,                 // JavaScript cannot read it (protects against XSS theft)
            Secure = true,                   // only sent over HTTPS (browsers treat localhost as secure)
            SameSite = SameSiteMode.Strict,  // never sent on requests started by other websites (CSRF)
            Path = cookieOptions.Value.Path, // only sent to /api/v1/auth/*
            Expires = session.RefreshTokenExpiresAtUtc,
            IsEssential = true
        });
        Response.Headers.CacheControl = "no-store";
        return new LoginResponse(session.AccessToken, session.AccessTokenExpiresAtUtc, session.User);
    }

    private void DeleteRefreshCookie() =>
        Response.Cookies.Delete(cookieOptions.Value.Name, new CookieOptions
        {
            HttpOnly = true,
            Secure = true,
            SameSite = SameSiteMode.Strict,
            Path = cookieOptions.Value.Path
        });

    private ObjectResult MissingCsrfHeader() => Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Missing security header",
        detail: $"This request must include the header '{CsrfHeaderName}: 1'.");
}
