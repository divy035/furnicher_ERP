using Furniture.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> b)
    {
        b.ToTable("Customers", t =>
        {
            t.HasCheckConstraint("CK_Customers_Name_NotBlank", "LEN(LTRIM(RTRIM([Name]))) > 0");
            t.HasCheckConstraint("CK_Customers_Phone_NotBlank", "LEN(LTRIM(RTRIM([Phone]))) > 0");
        });

        b.HasKey(x => x.Id);

        b.Property(x => x.Code).HasMaxLength(20).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasDatabaseName("IX_Customers_Code"); // no two customers can share a code

        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.Phone).HasMaxLength(20).IsRequired();
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.Property(x => x.RowVersion).IsRowVersion();

        // Fast search by name / phone on the Customers / Khata screen.
        b.HasIndex(x => x.Name);
        b.HasIndex(x => x.Phone);

        b.HasCreatedByUser();
        b.HasUpdatedByUser();
    }
}
