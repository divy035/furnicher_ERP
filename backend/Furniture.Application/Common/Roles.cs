namespace Furniture.Application.Common;

/// <summary>The two roles in the app. Every user has exactly one.</summary>
public static class Roles
{
    /// <summary>Owner/manager: everything, including user management and sensitive actions.</summary>
    public const string Admin = "Admin";

    /// <summary>Shop staff: day-to-day customers, sales and payments (permissions refined per phase).</summary>
    public const string Staff = "Staff";

    /// <summary>
    /// Platform owner: creates and manages tenants (businesses). Belongs to NO tenant, so it can
    /// never see any business's customers, khata or invoices. Not assignable from the Users API.
    /// </summary>
    public const string SuperAdmin = "SuperAdmin";

    /// <summary>The roles a tenant Admin can give to a user of their business.</summary>
    public static readonly IReadOnlyList<string> All = [Admin, Staff];

    public static bool IsValid(string? role) => role is Admin or Staff;
}

/// <summary>Names of authorization policies, used in [Authorize(Policy = ...)].</summary>
public static class Policies
{
    public const string AdminOnly = "AdminOnly";
    public const string StaffOrAdmin = "StaffOrAdmin";
    public const string SuperAdminOnly = "SuperAdminOnly";
    /// <summary>Any logged-in user (Admin, Staff or Super Admin): own account endpoints.</summary>
    public const string AnyUser = "AnyUser";
}
