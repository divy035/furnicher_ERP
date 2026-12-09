namespace Furniture.Application.Interfaces;

/// <summary>
/// The logged-in user making the current request. The database layer uses this to
/// stamp CreatedBy/UpdatedBy automatically, and the audit log uses it to record who did what.
/// All values are null when nobody is logged in (e.g. during login itself).
/// </summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    string? UserName { get; }
    string? IpAddress { get; }

    /// <summary>True if the logged-in user has the Admin role. Used where Staff see less (e.g. cost prices).</summary>
    bool IsAdmin { get; }
}
