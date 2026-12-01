using Furniture.Domain.Common;
using Furniture.Domain.Enums;

namespace Furniture.Domain.Entities;

/// <summary>
/// Record of an important action (login, customer change, sale, payment, reversal, user change).
/// Never contains passwords, tokens or other secrets. Immutable.
/// </summary>
public class AuditLog : Entity, IImmutableEntity
{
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
/// Business profile and switches. There is exactly ONE row (Id = 1), enforced by the database.
/// </summary>
public class BusinessSettings : IUpdatedAudit
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;
    public string BusinessName { get; set; } = string.Empty;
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
public class DocumentCounter
{
    public DocumentType DocumentType { get; set; }
    public string Prefix { get; set; } = string.Empty;
    public long NextNumber { get; set; } = 1;
    /// <summary>Digits to pad to: 5 → C-00001.</summary>
    public int PadLength { get; set; }

    public string Format(long number) => Prefix + number.ToString().PadLeft(PadLength, '0');
}
