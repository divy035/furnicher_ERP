namespace Furniture.Infrastructure.Identity;

/// <summary>
/// A long-lived login session. The browser holds the raw token in an HttpOnly cookie;
/// the database stores ONLY its SHA-256 hash, so a database leak does not leak sessions.
///
/// Rotation: every refresh revokes this token and issues a new one in the same "family".
/// If a revoked token is ever presented again, someone copied it — the whole family is revoked.
/// </summary>
public class RefreshToken
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    /// <summary>All tokens descended from one login share a family id.</summary>
    public Guid FamilyId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public string? CreatedByIp { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public string? RevokedReason { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
}
