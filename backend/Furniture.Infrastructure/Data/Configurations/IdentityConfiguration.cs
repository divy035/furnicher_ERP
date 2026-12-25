using Furniture.Application.Common;
using Furniture.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> b)
    {
        b.Property(x => x.FullName).HasMaxLength(100).IsRequired();

        // User names are unique PER BUSINESS ("admin" can exist in every tenant). Identity's own
        // index (unique on the name alone) is replaced by one on (TenantId, name), same index name.
        // Super Admins have TenantId NULL; SQL Server treats NULLs as equal here, so their names are unique too.
        var identityIndex = b.Metadata.GetIndexes()
            .FirstOrDefault(i => i.Properties.Count == 1 && i.Properties[0].Name == nameof(ApplicationUser.NormalizedUserName));
        if (identityIndex is not null)
        {
            b.Metadata.RemoveIndex(identityIndex);
        }
        b.HasIndex(x => new { x.TenantId, x.NormalizedUserName })
            .IsUnique()
            .HasDatabaseName("UserNameIndex")
            .HasFilter("[NormalizedUserName] IS NOT NULL");

        b.HasOne<Furniture.Domain.Entities.Tenant>().WithMany()
            .HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);
    }
}

/// <summary>
/// The Admin and Staff roles exist in every environment (required configuration, not demo data).
/// Fixed ids keep the migration stable.
/// </summary>
internal sealed class RoleConfiguration : IEntityTypeConfiguration<IdentityRole<Guid>>
{
    public static readonly Guid AdminRoleId = Guid.Parse("6f1c2b0e-4a57-4c2e-9d1a-0a6b1c9e7a01");
    public static readonly Guid StaffRoleId = Guid.Parse("6f1c2b0e-4a57-4c2e-9d1a-0a6b1c9e7a02");
    public static readonly Guid SuperAdminRoleId = Guid.Parse("6f1c2b0e-4a57-4c2e-9d1a-0a6b1c9e7a03");

    public void Configure(EntityTypeBuilder<IdentityRole<Guid>> b)
    {
        b.HasData(
            new IdentityRole<Guid>
            {
                Id = AdminRoleId, Name = Roles.Admin, NormalizedName = Roles.Admin.ToUpperInvariant(),
                ConcurrencyStamp = "9b0c3e64-1a1f-4d39-8a55-2f7d2e1c0a01"
            },
            new IdentityRole<Guid>
            {
                Id = StaffRoleId, Name = Roles.Staff, NormalizedName = Roles.Staff.ToUpperInvariant(),
                ConcurrencyStamp = "9b0c3e64-1a1f-4d39-8a55-2f7d2e1c0a02"
            },
            new IdentityRole<Guid>
            {
                Id = SuperAdminRoleId, Name = Roles.SuperAdmin, NormalizedName = Roles.SuperAdmin.ToUpperInvariant(),
                ConcurrencyStamp = "9b0c3e64-1a1f-4d39-8a55-2f7d2e1c0a03"
            });
    }
}

internal sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.ToTable("RefreshTokens");
        b.HasKey(x => x.Id);
        b.Property(x => x.TokenHash).HasMaxLength(64).IsRequired(); // SHA-256 as hex
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.FamilyId);
        b.HasIndex(x => x.UserId);
        b.Property(x => x.CreatedByIp).HasMaxLength(45);
        b.Property(x => x.RevokedReason).HasMaxLength(100);

        b.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
