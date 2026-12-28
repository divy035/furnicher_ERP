namespace Furniture.Application.DTOs.Tenants;

/// <summary>
/// Create a new business (Super Admin only) together with its first Admin user.
/// <para><b>code</b>: the short login code typed on the login page, e.g. "om-interior"
/// (3-30 characters: lower-case letters, digits and '-'). It cannot be the same as another tenant's.</para>
/// <para><b>adminUserName / adminPassword</b>: what the business's Admin types on the login page
/// (together with the code).</para>
/// </summary>
public sealed record CreateTenantRequest(
    string Code,
    string Name,
    string AdminUserName,
    string AdminFullName,
    string AdminPassword);

/// <summary>
/// Change a business (Super Admin only): code, name, active/inactive, and its main Admin's user name,
/// full name and password. Leave <b>adminUserName</b>, <b>adminFullName</b> or <b>adminPassword</b>
/// empty (null) to keep them as they are. A new password signs that Admin out everywhere.
/// </summary>
public sealed record UpdateTenantRequest(
    string Code,
    string Name,
    bool IsActive,
    string? AdminUserName = null,
    string? AdminFullName = null,
    string? AdminPassword = null);

/// <summary>
/// One business. <b>admin*</b> = its main Admin (the first Admin created for it).
/// <b>deletedAtUtc</b> is set when the business was (soft) deleted; it can be restored.
/// The password is never returned.
/// </summary>
public sealed record TenantResponse(
    Guid Id,
    string Code,
    string Name,
    bool IsActive,
    int UserCount,
    DateTime CreatedAtUtc,
    Guid? AdminUserId = null,
    string? AdminUserName = null,
    string? AdminFullName = null,
    DateTime? DeletedAtUtc = null,
    bool HasLogo = false);

/// <summary>A stored logo image (content type decided from the file's content).</summary>
public sealed record LogoFile(string ContentType, byte[] Data, DateTime? UpdatedAtUtc);
