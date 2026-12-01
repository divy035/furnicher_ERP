using Furniture.Application.DTOs.Users;

namespace Furniture.Application.Interfaces;

/// <summary>User management. Every method except CreateInitialAdminAsync is for Admins only.</summary>
public interface IUserAdminService
{
    Task<IReadOnlyList<UserResponse>> ListAsync(CancellationToken cancellationToken);
    Task<UserResponse> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<UserResponse> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken);
    Task<UserResponse> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken);
    Task<UserResponse> DeactivateAsync(Guid id, CancellationToken cancellationToken);
    Task<UserResponse> ActivateAsync(Guid id, CancellationToken cancellationToken);
    Task ResetPasswordAsync(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// One-time setup of the first administrator (used by the "create-admin" command).
    /// Refuses if any Admin already exists.
    /// </summary>
    Task<UserResponse> CreateInitialAdminAsync(CreateUserRequest request, CancellationToken cancellationToken);
}
