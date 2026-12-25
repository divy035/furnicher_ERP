using Furniture.Domain.Entities;
using Furniture.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("Payments", t =>
        {
            // Zero or negative payments are impossible, even if application code has a bug.
            t.HasCheckConstraint("CK_Payments_Amount_Positive", "[Amount] > 0");
            t.HasCheckConstraint("CK_Payments_Reversal_HasReason",
                "[Status] <> 'Reversed' OR ([ReversedAtUtc] IS NOT NULL AND LEN(LTRIM(RTRIM(ISNULL([ReversalReason], '')))) > 0)");
        });

        b.HasKey(x => x.Id);
        b.Property(x => x.ReceiptNumber).HasMaxLength(30).IsRequired();
        b.HasIndex(x => new { x.TenantId, x.ReceiptNumber }).IsUnique().HasDatabaseName("IX_Payments_ReceiptNumber");
        b.Property(x => x.Mode).HasConversion<string>().HasMaxLength(ConfigurationHelpers.EnumLength);
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(ConfigurationHelpers.EnumLength);
        b.Property(x => x.ReferenceNumber).HasMaxLength(100);
        b.Property(x => x.Notes).HasMaxLength(1000);
        b.Property(x => x.ReversalReason).HasMaxLength(500);

        b.HasIndex(x => x.ClientRequestId)
            .IsUnique()
            .HasFilter("[ClientRequestId] IS NOT NULL");
        b.HasIndex(x => x.PaymentDate);

        b.HasOne(x => x.Customer).WithMany(c => c.Payments)
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => x.ReversedByUserId).OnDelete(DeleteBehavior.Restrict);

        b.HasCreatedByUser();
        b.HasUpdatedByUser();
    }
}
