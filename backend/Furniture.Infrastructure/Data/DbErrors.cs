using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Data;

/// <summary>Recognises specific SQL Server errors so they can become friendly messages.</summary>
internal static class DbErrors
{
    // 2601 = duplicate key in a unique index, 2627 = duplicate key in a unique constraint.
    private static readonly int[] UniqueViolationNumbers = [2601, 2627];

    /// <summary>True if the save failed because a unique index (optionally a specific one) was violated.</summary>
    public static bool IsUniqueViolation(this DbUpdateException exception, string? indexName = null) =>
        exception.GetBaseException() is SqlException sql &&
        UniqueViolationNumbers.Contains(sql.Number) &&
        (indexName is null || sql.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase));
}
