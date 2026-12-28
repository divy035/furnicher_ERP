using Furniture.Application.DTOs.Tenants;
using Furniture.Application.DTOs.Users;

namespace Furniture.Application.Interfaces;

/// <summary>Tenant (business) management for the Super Admin: full CRUD (delete = soft delete).</summary>
public interface ITenantAdminService
{
    /// <summary>All businesses. Deleted ones only when <paramref name="includeDeleted"/> is true.</summary>
    Task<IReadOnlyList<TenantResponse>> ListAsync(bool includeDeleted, CancellationToken cancellationToken);

    /// <summary>One business (also a deleted one, so it can be found and restored).</summary>
    Task<TenantResponse> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Creates the tenant, its settings and number counters, and its first Admin — all or nothing.</summary>
    Task<TenantResponse> CreateAsync(CreateTenantRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Changes code/name/active and (optionally) the main Admin's user name, full name and password — all or nothing.
    /// Deactivating signs out every user of the tenant immediately. A deleted tenant must be restored first.
    /// </summary>
    Task<TenantResponse> UpdateAsync(Guid id, UpdateTenantRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Soft delete: the tenant is switched off and hidden, every user is signed out, but NO data is removed.
    /// </summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Undoes a soft delete: the tenant is visible and active again.</summary>
    Task<TenantResponse> RestoreAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Adds or replaces the business's logo (PNG/JPG/WEBP/safe SVG, max 512 KB; checked from the content).</summary>
    Task<TenantResponse> SetLogoAsync(Guid id, byte[] data, CancellationToken cancellationToken);

    /// <summary>Removes the business's logo (nothing happens if it has none).</summary>
    Task<TenantResponse> RemoveLogoAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The logo of a business, or null when it has none.</summary>
    Task<LogoFile?> GetLogoAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// One-time setup of the first Super Admin (the "create-super-admin" command).
    /// Refuses if a Super Admin already exists.
    /// </summary>
    Task<UserResponse> CreateInitialSuperAdminAsync(string userName, string fullName, string password,
        CancellationToken cancellationToken);
}
