using Furniture.Application.DTOs.Auth;

namespace Furniture.Application.Interfaces;

public interface IAuthService
{
    /// <summary>Returns a new session, or null if the login failed for ANY reason (same response every time, so attackers learn nothing).</summary>
    Task<AuthSession?> LoginAsync(LoginRequest request, CancellationToken cancellationToken);

    /// <summary>Swaps a valid refresh token for a new session (rotation). Null if the token is invalid, expired, revoked or reused.</summary>
    Task<AuthSession?> RefreshAsync(string refreshToken, CancellationToken cancellationToken);

    /// <summary>Revokes the refresh token (if any). Always succeeds.</summary>
    Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken);

    Task<UserSummary> GetCurrentUserAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Changes the user's own password and signs out all their sessions.</summary>
    Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken);
}
