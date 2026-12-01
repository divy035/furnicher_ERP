using Furniture.Domain.Common;
using Furniture.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Furniture.Infrastructure.Data.Configurations;

/// <summary>Shared rules used by several table configurations.</summary>
internal static class ConfigurationHelpers
{
    public const int EnumLength = 30;
    /// <summary>Quantities allow 3 decimals (e.g. 12.375 sq ft). Money uses the (18,2) default.</summary>
    public const int QuantityPrecision = 18;
    public const int QuantityScale = 3;

    /// <summary>CreatedByUserId must point to a real user. Users can't be deleted while referenced.</summary>
    public static void HasCreatedByUser<T>(this EntityTypeBuilder<T> builder)
        where T : class, ICreatedAudit
    {
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => x.CreatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }

    public static void HasUpdatedByUser<T>(this EntityTypeBuilder<T> builder)
        where T : class, IUpdatedAudit
    {
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(x => x.UpdatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
