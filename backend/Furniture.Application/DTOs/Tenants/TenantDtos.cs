namespace Furniture.Application.DTOs.Tenants;

/// <summary>
/// Create a new business (Super Admin only) together with its first Admin user.
/// <para><b>code</b>: the short login code typed on the login page, e.g. "om-interior"
/// (3-30 characters: lower-case letters, digits and '-'). It cannot be the same as another tenant's.</para>
/// </summary>
public sealed record CreateTenantRequest(
    string Code,
    string Name,
    string AdminUserName,
    string AdminFullName,
    string AdminPassword);

/// <summary>Rename a tenant, change its login code, or activate/deactivate it (Super Admin only).</summary>
public sealed record UpdateTenantRequest(string Code, string Name, bool IsActive);

public sealed record TenantResponse(
    Guid Id,
    string Code,
    string Name,
    bool IsActive,
    int UserCount,
    DateTime CreatedAtUtc);
