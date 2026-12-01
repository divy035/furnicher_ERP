using Furniture.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> b)
    {
        b.ToTable("LedgerEntries", t =>
        {
            // Every entry is EITHER a debit OR a credit, and never zero.
            t.HasCheckConstraint("CK_LedgerEntries_DebitOrCredit",
                "([Debit] > 0 AND [Credit] = 0) OR ([Credit] > 0 AND [Debit] = 0)");
            t.HasCheckConstraint("CK_LedgerEntries_Description_NotBlank",
                "LEN(LTRIM(RTRIM([Description]))) > 0");
        });

        b.HasKey(x => x.Id);
        b.Ignore(x => x.SignedAmount);

        // Auto-increment number from SQL Server: stable tie-breaker for ordering.
        b.Property(x => x.EntryNumber).UseIdentityColumn();
        b.Property(x => x.EntryNumber).Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
        b.HasIndex(x => x.EntryNumber).IsUnique();

        b.Property(x => x.EntryType).HasConversion<string>().HasMaxLength(ConfigurationHelpers.EnumLength);
        b.Property(x => x.Description).HasMaxLength(500).IsRequired();
        b.Property(x => x.ReferenceNumber).HasMaxLength(50);
        b.Property(x => x.Reason).HasMaxLength(500);

        b.HasOne(x => x.Customer).WithMany(c => c.LedgerEntries)
            .HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Sale).WithMany()
            .HasForeignKey(x => x.SaleId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Payment).WithMany()
            .HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ReversesEntry).WithMany()
            .HasForeignKey(x => x.ReversesEntryId).OnDelete(DeleteBehavior.Restrict);

        // Customer ledger in date order (used for running balance).
        b.HasIndex(x => new { x.CustomerId, x.EntryDate, x.EntryNumber })
            .HasDatabaseName("IX_LedgerEntries_Customer_Date_Number");

        // A customer can have only ONE opening balance entry.
        b.HasIndex(x => x.CustomerId)
            .IsUnique()
            .HasFilter("[EntryType] = 'OpeningBalance'")
            .HasDatabaseName("UX_LedgerEntries_OneOpeningBalancePerCustomer");

        // A sale/payment can produce each type of entry only ONCE
        // (e.g. one "Sale" charge, one "SaleCancellation"). Stops double-posting on retries.
        b.HasIndex(x => new { x.SaleId, x.EntryType })
            .IsUnique()
            .HasFilter("[SaleId] IS NOT NULL")
            .HasDatabaseName("UX_LedgerEntries_Sale_EntryType");
        b.HasIndex(x => new { x.PaymentId, x.EntryType })
            .IsUnique()
            .HasFilter("[PaymentId] IS NOT NULL")
            .HasDatabaseName("UX_LedgerEntries_Payment_EntryType");

        // An entry can be reversed only once.
        b.HasIndex(x => x.ReversesEntryId)
            .IsUnique()
            .HasFilter("[ReversesEntryId] IS NOT NULL")
            .HasDatabaseName("UX_LedgerEntries_ReversesEntry");

        b.HasCreatedByUser();
    }
}
