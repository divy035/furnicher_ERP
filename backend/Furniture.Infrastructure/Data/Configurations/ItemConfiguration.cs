using Furniture.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

internal sealed class ItemCategoryConfiguration : IEntityTypeConfiguration<ItemCategory>
{
    public void Configure(EntityTypeBuilder<ItemCategory> b)
    {
        b.ToTable("ItemCategories");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(100).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.Name }).IsUnique().HasDatabaseName("IX_ItemCategories_Name");
        b.HasCreatedByUser();
        b.HasUpdatedByUser();
    }
}

internal sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    public void Configure(EntityTypeBuilder<Item> b)
    {
        b.ToTable("Items", t =>
        {
            t.HasCheckConstraint("CK_Items_SellingPrice_NonNegative", "[SellingPrice] >= 0");
            t.HasCheckConstraint("CK_Items_CostPrice_NonNegative", "[CostPrice] IS NULL OR [CostPrice] >= 0");
            t.HasCheckConstraint("CK_Items_Code_NotBlank", "LEN(LTRIM(RTRIM([Code]))) > 0");
            // A service (TracksStock = 0) can never hold stock.
            t.HasCheckConstraint("CK_Items_Service_NoStock", "[TracksStock] = 1 OR [CurrentStock] = 0");
        });

        b.HasKey(x => x.Id);
        b.Property(x => x.Code).HasMaxLength(50).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.Code }).IsUnique().HasDatabaseName("IX_Items_Code"); // SKU must be unique
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.HasIndex(x => x.Name);
        b.Property(x => x.Description).HasMaxLength(1000);
        b.Property(x => x.Unit).HasMaxLength(20).IsRequired();
        b.Property(x => x.CurrentStock).HasPrecision(ConfigurationHelpers.QuantityPrecision, ConfigurationHelpers.QuantityScale);
        b.Property(x => x.TracksStock).HasDefaultValue(true);
        b.Property(x => x.RowVersion).IsRowVersion();

        // Filtering/sorting the item list by category and by stock.
        b.HasIndex(x => x.CategoryId);

        b.HasOne(x => x.Category).WithMany(c => c.Items)
            .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);

        b.HasCreatedByUser();
        b.HasUpdatedByUser();
    }
}

internal sealed class StockMovementConfiguration : IEntityTypeConfiguration<StockMovement>
{
    public void Configure(EntityTypeBuilder<StockMovement> b)
    {
        b.ToTable("StockMovements", t =>
            t.HasCheckConstraint("CK_StockMovements_Quantity_NotZero", "[Quantity] <> 0"));

        b.HasKey(x => x.Id);
        b.Property(x => x.MovementType).HasConversion<string>().HasMaxLength(ConfigurationHelpers.EnumLength);
        b.Property(x => x.Quantity).HasPrecision(ConfigurationHelpers.QuantityPrecision, ConfigurationHelpers.QuantityScale);
        b.Property(x => x.Reason).HasMaxLength(500);

        b.HasOne(x => x.Item).WithMany(i => i.StockMovements)
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Sale).WithMany()
            .HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SaleLine).WithMany()
            .HasForeignKey(x => x.SaleLineId).OnDelete(DeleteBehavior.Restrict);

        b.HasIndex(x => new { x.ItemId, x.MovementDate });

        // Each sale line reduces stock exactly once (and is restored at most once on cancellation).
        b.HasIndex(x => new { x.SaleLineId, x.MovementType })
            .IsUnique()
            .HasFilter("[SaleLineId] IS NOT NULL")
            .HasDatabaseName("UX_StockMovements_SaleLine_Type");

        b.HasCreatedByUser();
    }
}
