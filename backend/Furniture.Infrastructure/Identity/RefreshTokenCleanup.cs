using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Identity;

/// <summary>
/// Housekeeping: every login/refresh adds a row to RefreshTokens, so old ones are removed now and then.
/// Only tokens that EXPIRED more than 30 days ago are deleted. Those can never be used again
/// (refresh rejects expired tokens), so deleting them cannot weaken the "stolen token reuse" detection
/// for any session that is still alive. Ledger, sales and payments are not touched.
/// </summary>
public sealed class RefreshTokenCleanup(AppDbContext db, TimeProvider clock)
{
    public static readonly TimeSpan RetentionAfterExpiry = TimeSpan.FromDays(30);

    /// <summary>Deletes the old tokens and returns how many were removed.</summary>
    public Task<int> DeleteLongExpiredAsync(CancellationToken cancellationToken)
    {
        var cutoff = clock.GetUtcNow().UtcDateTime - RetentionAfterExpiry;
        return db.RefreshTokens
            .Where(t => t.ExpiresAtUtc < cutoff)
            .ExecuteDeleteAsync(cancellationToken);
    }
}
