using Furniture.Application.Interfaces;
using Furniture.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Furniture.Infrastructure.Data.Interceptors;

/// <summary>
/// Runs automatically every time EF Core saves changes. It:
/// 1. Stamps CreatedAtUtc/CreatedByUserId and UpdatedAtUtc/UpdatedByUserId, so no
///    developer can forget to record who did what.
/// 2. Blocks hard-deletes of ANY business record (customers, sales, payments, ledger...).
///    Records are deactivated, cancelled or reversed instead.
/// 3. Blocks edits to immutable history (ledger entries, stock movements, audit logs).
/// </summary>
public sealed class AuditingSaveChangesInterceptor(ICurrentUser currentUser, TimeProvider clock)
    : SaveChangesInterceptor
{
    private static readonly System.Reflection.Assembly DomainAssembly = typeof(Entity).Assembly;

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var userId = currentUser.UserId;

        foreach (var entry in context.ChangeTracker.Entries())
        {
            var isBusinessRecord = entry.Entity.GetType().Assembly == DomainAssembly;

            if (isBusinessRecord && entry.State == EntityState.Deleted)
            {
                throw new InvalidOperationException(
                    $"{entry.Entity.GetType().Name} records cannot be deleted. " +
                    "Deactivate, cancel or reverse them instead.");
            }

            if (entry.Entity is IImmutableEntity && entry.State == EntityState.Modified)
            {
                throw new InvalidOperationException(
                    $"{entry.Entity.GetType().Name} records cannot be changed after they are saved. " +
                    "Add a reversal or adjustment entry instead.");
            }

            if (entry.State == EntityState.Added && entry.Entity is ICreatedAudit created)
            {
                created.CreatedAtUtc = now;
                created.CreatedByUserId = userId;
            }

            if (entry.State == EntityState.Modified && entry.Entity is IUpdatedAudit updated)
            {
                updated.UpdatedAtUtc = now;
                updated.UpdatedByUserId = userId;
            }
        }
    }
}
