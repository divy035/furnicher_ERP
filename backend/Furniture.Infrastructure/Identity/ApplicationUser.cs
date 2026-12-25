using Microsoft.AspNetCore.Identity;

namespace Furniture.Infrastructure.Identity;

/// <summary>
/// A person who can log in (Admin or Staff). Built on ASP.NET Core Identity, which
/// stores only a secure password HASH — never the password itself.
/// Users are deactivated, not deleted, because their id is recorded on every
/// transaction they created.
/// </summary>
public class ApplicationUser : IdentityUser<Guid>
{
    /// <summary>The business this user belongs to. Null only for a Super Admin (platform owner).</summary>
    public Guid? TenantId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
}
