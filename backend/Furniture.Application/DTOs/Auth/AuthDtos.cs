namespace Furniture.Application.DTOs.Auth;

/// <summary>Login form.</summary>
public sealed record LoginRequest(string UserName, string Password);

/// <summary>What the client receives after login/refresh. The refresh token is NOT here — it is sent only as an HttpOnly cookie.</summary>
public sealed record LoginResponse(string AccessToken, DateTime AccessTokenExpiresAtUtc, UserSummary User);

/// <summary>The logged-in user's basic details.</summary>
public sealed record UserSummary(Guid Id, string UserName, string FullName, IReadOnlyList<string> Roles);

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
