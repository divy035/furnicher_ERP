namespace Furniture.Infrastructure.Identity;

/// <summary>
/// Locking an account after repeated wrong passwords (section "AccountLockout" in appsettings).
/// ON by default and in Production: it stops anyone from guessing passwords.
/// appsettings.Development.json switches it OFF so a developer on their own computer is never locked out.
/// </summary>
public sealed class AccountLockoutSettings
{
    public const string SectionName = "AccountLockout";

    /// <summary>When false, wrong passwords are still refused and audited, but the account is never locked.</summary>
    public bool Enabled { get; set; } = true;

    public int MaxFailedAttempts { get; set; } = 5;

    public int LockoutMinutes { get; set; } = 15;
}
