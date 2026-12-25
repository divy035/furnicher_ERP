using Furniture.Application.Interfaces;
using Furniture.Domain.Entities;
using Furniture.Infrastructure.Data;

namespace Furniture.Infrastructure.Auditing;

/// <summary>Stores audit records in the AuditLogs table.</summary>
public sealed class AuditLogger(AppDbContext db, ICurrentUser currentUser, TimeProvider clock) : IAuditLogger
{
    private const int MaxDetailsLength = 4000;

    public void Add(string action, string? entityType = null, string? entityId = null, string? details = null,
        Guid? userId = null, string? userName = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            TenantId = db.CurrentTenantId,
            OccurredAtUtc = clock.GetUtcNow().UtcDateTime,
            UserId = userId ?? currentUser.UserId,
            UserName = Truncate(userName ?? currentUser.UserName, 256),
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = Truncate(details, MaxDetailsLength),
            IpAddress = Truncate(currentUser.IpAddress, 45)
        });
    }

    public async Task LogAsync(string action, string? entityType = null, string? entityId = null, string? details = null,
        Guid? userId = null, string? userName = null, CancellationToken cancellationToken = default)
    {
        Add(action, entityType, entityId, details, userId, userName);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
