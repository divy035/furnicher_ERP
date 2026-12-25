namespace Furniture.Application.Interfaces;

/// <summary>
/// The business (tenant) the current request works in. Set once per request from the logged-in
/// user's token (or during login from the business code typed on the login page).
/// The database uses it to show and save ONLY this tenant's data.
/// Null means "no business": a Super Admin, or nobody logged in — then no business data is visible.
/// </summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
    string? TenantCode { get; }

    /// <summary>For the security infrastructure only (token validation, login, tenant creation).</summary>
    void Set(Guid? tenantId, string? tenantCode);
}
