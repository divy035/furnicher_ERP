using Furniture.Domain.Common;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("AuditLogs");
        b.HasKey(x => x.Id);
        b.Property(x => x.UserName).HasMaxLength(256);
        b.Property(x => x.Action).HasMaxLength(100).IsRequired();
        b.Property(x => x.EntityType).HasMaxLength(100);
        b.Property(x => x.EntityId).HasMaxLength(100);
        b.Property(x => x.Details).HasMaxLength(4000);
        b.Property(x => x.IpAddress).HasMaxLength(45);

        // No foreign key to users on purpose: failed-login events have no user,
        // and the audit trail must never be blocked by other data.
        b.HasIndex(x => x.OccurredAtUtc);
        b.HasIndex(x => new { x.EntityType, x.EntityId });
        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.TenantId);
    }
}

internal sealed class BusinessSettingsConfiguration : IEntityTypeConfiguration<BusinessSettings>
{
    public void Configure(EntityTypeBuilder<BusinessSettings> b)
    {
        // One row per tenant: the tenant id IS the key. The row is created together with the tenant.
        b.ToTable("BusinessSettings");
        b.HasKey(x => x.TenantId);
        b.Property(x => x.TenantId).ValueGeneratedNever();
        b.Property(x => x.BusinessName).HasMaxLength(200).IsRequired();
        b.Property(x => x.OwnerName).HasMaxLength(200);
        b.Property(x => x.Tagline).HasMaxLength(200);
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.Phone).HasMaxLength(20);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.GstNumber).HasMaxLength(15);
        b.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();

        b.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);
        // No seed row any more: each tenant's settings row is created with the tenant (TenantSetup).
    }
}

internal sealed class DocumentCounterConfiguration : IEntityTypeConfiguration<DocumentCounter>
{
    public void Configure(EntityTypeBuilder<DocumentCounter> b)
    {
        b.ToTable("DocumentCounters", t =>
            t.HasCheckConstraint("CK_DocumentCounters_NextNumber_Positive", "[NextNumber] > 0"));

        // Each tenant has its own set of counters (created with the tenant, see TenantSetup).
        b.HasKey(x => new { x.TenantId, x.DocumentType });
        b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(ConfigurationHelpers.EnumLength);
        b.Property(x => x.Prefix).HasMaxLength(10).IsRequired();
    }
}

internal sealed class TenantLogoConfiguration : IEntityTypeConfiguration<TenantLogo>
{
    public void Configure(EntityTypeBuilder<TenantLogo> b)
    {
        // Largest logo: 512 KB (Application.Validators.LogoRules.MaxBytes) — keeps backups and page loads light.
        b.ToTable("TenantLogos", t => t.HasCheckConstraint("CK_TenantLogos_Size",
            $"DATALENGTH([Data]) BETWEEN 1 AND {Furniture.Application.Validators.LogoRules.MaxBytes}"));
        b.HasKey(x => x.TenantId); // at most one logo per tenant
        b.Property(x => x.ContentType).HasMaxLength(50).IsRequired();
        b.Property(x => x.Data).IsRequired();
        b.HasOne<Tenant>().WithOne().HasForeignKey<TenantLogo>(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
        b.HasUpdatedByUser();
    }
}

internal sealed class TenantConfiguration : IEntityTypeConfiguration<Tenant>
{
    public void Configure(EntityTypeBuilder<Tenant> b)
    {
        b.ToTable("Tenants");
        b.HasKey(x => x.Id);
        b.Property(x => x.Code).HasMaxLength(30).IsRequired();
        b.HasIndex(x => x.Code).IsUnique(); // the login code identifies exactly one business
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Ignore(x => x.IsDeleted);
        // A deleted tenant is never active (so nobody can log in to it).
        b.ToTable(t => t.HasCheckConstraint("CK_Tenants_Deleted_NotActive", "[DeletedAtUtc] IS NULL OR [IsActive] = 0"));

        b.HasCreatedByUser();
        b.HasUpdatedByUser();
    }
}
