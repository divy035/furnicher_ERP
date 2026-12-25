using Furniture.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

internal sealed class QuotationConfiguration : IEntityTypeConfiguration<Quotation>
{
    public void Configure(EntityTypeBuilder<Quotation> b)
    {
        b.ToTable("Quotations", t =>
            t.HasCheckConstraint("CK_Quotations_GrandTotal_NonNegative", "[GrandTotal] >= 0"));

        b.HasKey(x => x.Id);
        b.Property(x => x.QuotationNumber).HasMaxLength(30).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.QuotationNumber }).IsUnique().HasDatabaseName("IX_Quotations_QuotationNumber");
        b.Property(x => x.ToName).HasMaxLength(200).IsRequired();
        b.Property(x => x.ToAddress).HasMaxLength(500);
        b.Property(x => x.ToPhone).HasMaxLength(20);
        b.Property(x => x.Terms).HasMaxLength(2000);
        b.HasIndex(x => x.QuotationDate);

        b.HasCreatedByUser();
        b.HasUpdatedByUser();
    }
}

internal sealed class QuotationLineConfiguration : IEntityTypeConfiguration<QuotationLine>
{
    public void Configure(EntityTypeBuilder<QuotationLine> b)
    {
        b.ToTable("QuotationLines", t =>
        {
            t.HasCheckConstraint("CK_QuotationLines_Size_Positive",
                "[LengthInch] > 0 AND [WidthInch] > 0 AND ([DepthInch] IS NULL OR [DepthInch] > 0)");
            t.HasCheckConstraint("CK_QuotationLines_Nangs_Positive", "[Nangs] > 0");
            t.HasCheckConstraint("CK_QuotationLines_Amounts_NonNegative",
                "[SqFt] >= 0 AND [Rate] >= 0 AND [Amount] >= 0");
            t.HasCheckConstraint("CK_QuotationLines_LineNumber_Positive", "[LineNumber] > 0");
        });

        b.HasKey(x => x.Id);
        b.Property(x => x.Description).HasMaxLength(200).IsRequired();
        // Sizes in inches use the decimal(18,2) default: up to 2 decimals (e.g. 14.5, 22.75).

        b.HasIndex(x => new { x.QuotationId, x.LineNumber }).IsUnique();

        // Quotations themselves are never deleted; lines are removed one by one when replaced.
        b.HasOne(x => x.Quotation).WithMany(q => q.Lines)
            .HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Restrict);

        b.HasCreatedByUser();
    }
}
