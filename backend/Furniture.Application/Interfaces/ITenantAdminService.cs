using Furniture.Application.DTOs.Tenants;
using Furniture.Application.DTOs.Users;

namespace Furniture.Application.Interfaces;

/// <summary>Tenant (business) management for the Super Admin.</summary>
public interface ITenantAdminService
{
    Task<IReadOnlyList<TenantResponse>> ListAsync(CancellationToken cancellationToken);
    Task<TenantResponse> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Creates the tenant, its settings and number counters, and its first Admin — all or nothing.</summary>
    Task<TenantResponse> CreateAsync(CreateTenantRequest request, CancellationToken cancellationToken);

    /// <summary>Deactivating signs out every user of the tenant immediately.</summary>
    Task<TenantResponse> UpdateAsync(Guid id, UpdateTenantRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// One-time setup of the first Super Admin (the "create-super-admin" command).
    /// Refuses if a Super Admin already exists.
    /// </summary>
    Task<UserResponse> CreateInitialSuperAdminAsync(string userName, string fullName, string password,
        CancellationToken cancellationToken);
}
