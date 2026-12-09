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
    }
}

internal sealed class BusinessSettingsConfiguration : IEntityTypeConfiguration<BusinessSettings>
{
    public void Configure(EntityTypeBuilder<BusinessSettings> b)
    {
        b.ToTable("BusinessSettings", t =>
            t.HasCheckConstraint("CK_BusinessSettings_SingleRow", $"[Id] = {BusinessSettings.SingletonId}"));

        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.BusinessName).HasMaxLength(200).IsRequired();
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.Phone).HasMaxLength(20);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.GstNumber).HasMaxLength(15);
        b.Property(x => x.CurrencyCode).HasMaxLength(3).IsRequired();

        b.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => x.UpdatedByUserId).OnDelete(DeleteBehavior.Restrict);

        // The single settings row. This is required configuration (all environments),
        // not demo data. The business name is changed from the Settings screen later.
        b.HasData(new BusinessSettings
        {
            Id = BusinessSettings.SingletonId,
            BusinessName = "My Furniture Business",
            CurrencyCode = Money.CurrencyCode,
            AllowNegativeStock = false,
            AllowAdvancePayments = true,
            TaxEnabled = false
        });
    }
}

internal sealed class DocumentCounterConfiguration : IEntityTypeConfiguration<DocumentCounter>
{
    public void Configure(EntityTypeBuilder<DocumentCounter> b)
    {
        b.ToTable("DocumentCounters", t =>
            t.HasCheckConstraint("CK_DocumentCounters_NextNumber_Positive", "[NextNumber] > 0"));

        b.HasKey(x => x.DocumentType);
        b.Property(x => x.DocumentType).HasConversion<string>().HasMaxLength(ConfigurationHelpers.EnumLength);
        b.Property(x => x.Prefix).HasMaxLength(10).IsRequired();

        // Required counters (all environments), starting at 1.
        b.HasData(
            new DocumentCounter { DocumentType = DocumentType.Customer, Prefix = "C-", NextNumber = 1, PadLength = 5 },
            new DocumentCounter { DocumentType = DocumentType.SaleInvoice, Prefix = "INV-", NextNumber = 1, PadLength = 6 },
            new DocumentCounter { DocumentType = DocumentType.PaymentReceipt, Prefix = "RCPT-", NextNumber = 1, PadLength = 6 },
            new DocumentCounter { DocumentType = DocumentType.LedgerAdjustment, Prefix = "ADJ-", NextNumber = 1, PadLength = 6 });
    }
}
