using Furniture.Domain.Common;
using Furniture.Domain.Enums;

namespace Furniture.Domain.Entities;

/// <summary>
/// Record of an important action (login, customer change, sale, payment, reversal, user change).
/// Never contains passwords, tokens or other secrets. Immutable.
/// </summary>
public class AuditLog : Entity, IImmutableEntity
{
    /// <summary>The business the action happened in. Null for platform (Super Admin) actions and unknown-business logins.</summary>
    public Guid? TenantId { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    /// <summary>Who did it. Null for anonymous events such as a failed login.</summary>
    public Guid? UserId { get; set; }
    public string? UserName { get; set; }
    /// <summary>Short action name, e.g. "Customer.Created", "Payment.Reversed", "Auth.LoginFailed".</summary>
    public string Action { get; set; } = string.Empty;
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    /// <summary>Small JSON or text summary of what changed (no secrets).</summary>
    public string? Details { get; set; }
    public string? IpAddress { get; set; }
}

/// <summary>
/// One business (tenant) using the app. Every business record belongs to exactly one tenant,
/// and users of one tenant can never see another tenant's data. Tenants are created by a
/// Super Admin and are deactivated, never deleted.
/// </summary>
public class Tenant : Entity, ICreatedAudit, IUpdatedAudit
{
    /// <summary>Short login code typed on the login page, e.g. "om-interior". Lower-case, unique.</summary>
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    /// <summary>A deactivated tenant's users cannot log in, and their open sessions stop working.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Soft delete: set when the Super Admin deletes the tenant. The row and ALL its data stay in the
    /// database (so it can be restored); a deleted tenant is hidden from the list and nobody can log in.
    /// </summary>
    public DateTime? DeletedAtUtc { get; set; }
    public Guid? DeletedByUserId { get; set; }
    public bool IsDeleted => DeletedAtUtc is not null;

    public DateTime CreatedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

/// <summary>
/// A tenant's logo (at most one per tenant), shown next to the business name in the app and on quotations.
/// Kept in its own table so the image bytes are never loaded when only the tenant row is needed
/// (every login and every request reads the tenant row).
/// </summary>
public class TenantLogo : IUpdatedAudit, IReplaceableEntity // a logo may be removed or replaced
{
    public Guid TenantId { get; set; }
    /// <summary>image/png, image/jpeg, image/webp or image/svg+xml (checked from the file's content, not its name).</summary>
    public string ContentType { get; set; } = string.Empty;
    public byte[] Data { get; set; } = [];
    public DateTime? UpdatedAtUtc { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

/// <summary>
/// Business profile and switches. Exactly ONE row per tenant (the tenant id is the key).
/// </summary>
public class BusinessSettings : ITenantOwned, IUpdatedAudit
{
    public Guid TenantId { get; set; }
    public string BusinessName { get; set; } = string.Empty;
    /// <summary>Owner / contact person printed under the name, e.g. "Pinkal Mewada".</summary>
    public string? OwnerName { get; set; }
    /// <summary>Short line about the business, e.g. "Furniture &amp; Interior Works".</summary>
    public string? Tagline { get; set; }
    public string? Address { get; set; }
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? GstNumber { get; set; }
    public string CurrencyCode { get; set; } = Money.CurrencyCode;

    /// <summary>Off by default: a sale cannot take stock below zero.</summary>
    public bool AllowNegativeStock { get; set; }
    /// <summary>On by default: a payment larger than the due amount becomes advance credit.</summary>
    public bool AllowAdvancePayments { get; set; } = true;
    /// <summary>Off until tax/GST rules are confirmed with the business.</summary>
    public bool TaxEnabled { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
    public Guid? UpdatedByUserId { get; set; }
}

/// <summary>
/// Counter used to generate gap-free, unique numbers (C-00001, INV-000001, RCPT-000001).
/// The counter is incremented inside the same database transaction as the record it
/// numbers, so a failed save does not "use up" a number and two users can never get the same one.
/// </summary>
public class DocumentCounter : ITenantOwned
{
    /// <summary>Each tenant has its own counters, so every business starts at C-00001, INV-000001…</summary>
    public Guid TenantId { get; set; }
    public DocumentType DocumentType { get; set; }
    public string Prefix { get; set; } = string.Empty;
    public long NextNumber { get; set; } = 1;
    /// <summary>Digits to pad to: 5 → C-00001.</summary>
    public int PadLength { get; set; }

    public string Format(long number) => Prefix + number.ToString().PadLeft(PadLength, '0');
}
