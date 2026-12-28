namespace Furniture.Application.DTOs.Auth;

/// <summary>
/// Login form. <b>tenantCode</b> is the business code (e.g. "om-interior"). Leave it empty only
/// for a Super Admin (platform) login.
/// </summary>
public sealed record LoginRequest(string UserName, string Password, string? TenantCode = null);

/// <summary>What the client receives after login/refresh. The refresh token is NOT here — it is sent only as an HttpOnly cookie.</summary>
public sealed record LoginResponse(string AccessToken, DateTime AccessTokenExpiresAtUtc, UserSummary User);

/// <summary>
/// The business a user belongs to (null for a Super Admin).
/// hasLogo = a logo can be fetched from GET /api/v1/branding/logo.
/// </summary>
public sealed record TenantSummary(Guid Id, string Code, string Name, bool HasLogo = false);

/// <summary>The logged-in user's basic details.</summary>
public sealed record UserSummary(Guid Id, string UserName, string FullName, IReadOnlyList<string> Roles,
    TenantSummary? Tenant = null);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

/// <summary>
/// Internal result of a successful login or refresh. Contains the raw refresh token,
/// which the controller puts in a cookie and never returns in a response body or log.
/// </summary>
public sealed record AuthSession(
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc,
    UserSummary User);
