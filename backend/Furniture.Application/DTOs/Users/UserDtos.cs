namespace Furniture.Application.DTOs.Users;

/// <summary>A user as shown on the Settings → Users screen. Never includes the password hash.</summary>
public sealed record UserResponse(
    Guid Id,
    string UserName,
    string FullName,
    string? Email,
    string Role,
    bool IsActive,
    bool IsLockedOut,
    DateTime CreatedAtUtc);

public sealed record CreateUserRequest(string UserName, string FullName, string? Email, string Password, string Role);

public sealed record UpdateUserRequest(string FullName, string? Email, string Role);

public sealed record ResetPasswordRequest(string NewPassword);
