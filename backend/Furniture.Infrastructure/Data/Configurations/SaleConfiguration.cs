using Furniture.Domain.Entities;
using Furniture.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

internal sealed class SaleConfiguration : IEntityTypeConfiguration<Sale>
{
    public const string QuotationActiveInvoiceIndex = "IX_Sales_QuotationId_Active";

    public void Configure(EntityTypeBuilder<Sale> b)
    {
        b.ToTable("Sales", t =>
        {
            t.HasCheckConstraint("CK_Sales_Totals_NonNegative",
                "[SubTotal] >= 0 AND [DiscountTotal] >= 0 AND [TaxTotal] >= 0 AND [GrandTotal] >= 0");
            t.HasCheckConstraint("CK_Sales_Cancellation_HasReason",
                "[Status] <> 'Cancelled' OR ([CancelledAtUtc] IS NOT NULL AND LEN(LTRIM(RTRIM(ISNULL([CancellationReason], '')))) > 0)");
        });

        b.HasKey(x => x.Id);
        b.Property(x => x.InvoiceNumber).HasMaxLength(30).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.InvoiceNumber }).IsUnique().HasDatabaseName("IX_Sales_InvoiceNumber");
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(ConfigurationHelpers.EnumLength);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.Property(x => x.CancellationReason).HasMaxLength(500);

        b.HasIndex(x => x.ClientRequestId)
            .IsUnique()
            .HasFilter("[ClientRequestId] IS NOT NULL");
        b.HasIndex(x => x.InvoiceDate);

        // One ACTIVE invoice per quotation. A cancelled one no longer counts, so it can be invoiced again.
        b.HasIndex(x => x.QuotationId)
            .IsUnique()
            .HasFilter("[QuotationId] IS NOT NULL AND [Status] = 'Active'")
            .HasDatabaseName(QuotationActiveInvoiceIndex);

        b.HasOne(x => x.Customer).WithMany(c => c.Sales)
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Quotation).WithMany()
            .HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => x.CancelledByUserId).OnDelete(DeleteBehavior.Restrict);

        b.HasCreatedByUser();
        b.HasUpdatedByUser();
    }
}

internal sealed class SaleLineConfiguration : IEntityTypeConfiguration<SaleLine>
{
    public const int SaleLineNameMaxLength = 300;

    public void Configure(EntityTypeBuilder<SaleLine> b)
    {
        b.ToTable("SaleLines", t =>
        {
            t.HasCheckConstraint("CK_SaleLines_Quantity_Positive", "[Quantity] > 0");
            t.HasCheckConstraint("CK_SaleLines_Amounts_NonNegative",
                "[UnitPrice] >= 0 AND [DiscountAmount] >= 0 AND [TaxAmount] >= 0 AND [LineTotal] >= 0");
            t.HasCheckConstraint("CK_SaleLines_TaxRate_Range", "[TaxRatePercent] >= 0 AND [TaxRatePercent] <= 100");
            t.HasCheckConstraint("CK_SaleLines_LineNumber_Positive", "[LineNumber] > 0");
        });

        b.HasKey(x => x.Id);
        // 300: a line made from a quotation carries the work description with its size (see SaleService).
        b.Property(x => x.ItemName).HasMaxLength(SaleLineNameMaxLength).IsRequired();
        b.Property(x => x.Unit).HasMaxLength(20).IsRequired();
        b.Property(x => x.Quantity).HasPrecision(ConfigurationHelpers.QuantityPrecision, ConfigurationHelpers.QuantityScale);
        b.Property(x => x.TaxRatePercent).HasPrecision(5, 2);

        b.HasIndex(x => new { x.SaleId, x.LineNumber }).IsUnique();

        b.HasOne(x => x.Sale).WithMany(s => s.Lines)
            .HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Item).WithMany()
            .HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);

        b.HasCreatedByUser();
    }
}
