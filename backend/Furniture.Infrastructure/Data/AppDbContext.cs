using Furniture.Application.Interfaces;
using Furniture.Domain.Common;
using Furniture.Domain.Entities;
using Furniture.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Data;

/// <summary>
/// The EF Core "unit of work" for the whole database. Each DbSet is one table.
/// Inherits Identity tables (AspNetUsers, AspNetRoles, ...) with GUID keys.
/// Table rules (keys, indexes, constraints) live in the Configurations folder.
///
/// MULTI-TENANCY: every business table has a TenantId column and a global query filter
/// "TenantId = the current request's tenant". So every query written anywhere in the app
/// (lists, reports, look-ups by id) automatically sees only the logged-in business's rows —
/// a developer cannot forget it. With no tenant (Super Admin, not logged in) no business row
/// is visible at all. Users are filtered the same way, so user names are per business.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantLogo> TenantLogos => Set<TenantLogo>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();
    public DbSet<ItemCategory> ItemCategories => Set<ItemCategory>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<Sale> Sales => Set<Sale>();
    public DbSet<SaleLine> SaleLines => Set<SaleLine>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<Quotation> Quotations => Set<Quotation>();
    public DbSet<QuotationLine> QuotationLines => Set<QuotationLine>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<BusinessSettings> BusinessSettings => Set<BusinessSettings>();
    public DbSet<DocumentCounter> DocumentCounters => Set<DocumentCounter>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    /// <summary>
    /// The tenant used by the query filters. EF Core reads this property again for every query
    /// (it becomes a SQL parameter), so it always reflects the current request.
    /// </summary>
    public Guid? CurrentTenantId => tenantContext.TenantId;

    /// <summary>The current request's tenant holder (used by the save interceptor and raw-SQL helpers).</summary>
    public ITenantContext Tenant => tenantContext;

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder); // Identity tables
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Every tenant-owned table: FK to Tenants (a tenant can never be deleted while it has data)
        // and the tenant query filter.
        foreach (var entityType in builder.Model.GetEntityTypes().ToList())
        {
            var clr = entityType.ClrType;
            if (!typeof(ITenantOwned).IsAssignableFrom(clr) || entityType.BaseType is not null)
            {
                continue;
            }
            builder.Entity(clr).HasOne(typeof(Tenant)).WithMany()
                .HasForeignKey(nameof(ITenantOwned.TenantId)).OnDelete(DeleteBehavior.Restrict);
            typeof(AppDbContext).GetMethod(nameof(ApplyTenantFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .MakeGenericMethod(clr).Invoke(this, [builder]);
        }

        // Users: a business user sees only users of the same business; a Super Admin (no tenant)
        // only Super Admins. This also makes Identity's "user name already taken" check per business.
        builder.Entity<ApplicationUser>().HasQueryFilter(u => u.TenantId == CurrentTenantId);
    }

    private void ApplyTenantFilter<T>(ModelBuilder builder) where T : class, ITenantOwned =>
        builder.Entity<T>().HasQueryFilter(e => e.TenantId == CurrentTenantId);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Default for every decimal column: decimal(18,2) = money in rupees and paise.
        // Quantities and percentages override this in their configurations.
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }
}
