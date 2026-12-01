namespace Furniture.Application.Common;

/// <summary>The two roles in the app. Every user has exactly one.</summary>
public static class Roles
{
    /// <summary>Owner/manager: everything, including user management and sensitive actions.</summary>
    public const string Admin = "Admin";

    /// <summary>Shop staff: day-to-day customers, sales and payments (permissions refined per phase).</summary>
    public const string Staff = "Staff";

    public static readonly IReadOnlyList<string> All = [Admin, Staff];

    public static bool IsValid(string? role) => role is Admin or Staff;
}

/// <summary>Names of authorization policies, used in [Authorize(Policy = ...)].</summary>
public static class Policies
{
    public const string AdminOnly = "AdminOnly";
    public const string StaffOrAdmin = "StaffOrAdmin";
}
