using Furniture.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Furniture.Infrastructure.Data;

/// <summary>
/// Adds a little sample data to the LOCAL DEVELOPMENT database so screens aren't empty
/// while building them. It only runs when the environment is Development AND the
/// setting "Seed:DevelopmentData" is true (see Program.cs). It never runs in production.
///
/// Only categories and items (with zero stock) are seeded. Customers, sales and payments
/// are NOT seeded, because they must be created through the real workflows so the
/// ledger stays correct.
/// </summary>
public sealed class DevelopmentDataSeeder(AppDbContext db, ILogger<DevelopmentDataSeeder> logger)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        var pending = await db.Database.GetPendingMigrationsAsync(cancellationToken);
        if (pending.Any())
        {
            logger.LogWarning(
                "Development seed skipped: the database has {Count} pending migration(s). " +
                "Run 'dotnet ef database update' first.", pending.Count());
            return;
        }

        // Sample items go into the oldest business only (if there is one yet).
        var tenant = await db.Tenants.AsNoTracking().OrderBy(t => t.CreatedAtUtc).FirstOrDefaultAsync(cancellationToken);
        if (tenant is null)
        {
            return;
        }
        db.Tenant.Set(tenant.Id, tenant.Code);

        if (await db.ItemCategories.AnyAsync(cancellationToken))
        {
            return; // already seeded
        }

        var sofa = new ItemCategory { Name = "Sofa" };
        var bed = new ItemCategory { Name = "Bed" };
        var table = new ItemCategory { Name = "Table" };
        var chair = new ItemCategory { Name = "Chair" };
        var storage = new ItemCategory { Name = "Wardrobe & Storage" };
        db.ItemCategories.AddRange(sofa, bed, table, chair, storage);

        db.Items.AddRange(
            new Item { Code = "DEV-SOFA-3S", Name = "3-Seater Fabric Sofa", Category = sofa, Unit = "pcs", SellingPrice = 24999m, CostPrice = 18000m, Description = "Development sample item" },
            new Item { Code = "DEV-BED-Q", Name = "Queen Size Wooden Bed", Category = bed, Unit = "pcs", SellingPrice = 32500m, CostPrice = 24000m, Description = "Development sample item" },
            new Item { Code = "DEV-DIN-6", Name = "6-Seater Dining Table Set", Category = table, Unit = "set", SellingPrice = 41000m, Description = "Development sample item" });

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Development seed data added (5 categories, 3 items).");
    }
}
