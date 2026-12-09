using Furniture.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Data;

/// <summary>
/// Hands out the next human-readable number (C-00001, INV-000001, RCPT-000001).
///
/// How it stays unique when many users save at the same moment:
///   One SQL statement increments the counter AND returns the old value
///   (UPDATE ... OUTPUT). SQL Server locks that counter row until the caller's
///   transaction commits, so a second request waits instead of reading the same number.
///   If the caller's save fails, the transaction rolls back and the number is
///   returned to the counter — no gaps, no duplicates.
///
/// MUST be called inside a transaction (db.Database.BeginTransactionAsync).
/// Used by customers now; invoices (Phase 6) and receipts (Phase 7) will reuse it.
/// </summary>
public sealed class DocumentNumberGenerator(AppDbContext db)
{
    public async Task<string> NextAsync(DocumentType type, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException(
                "Document numbers must be generated inside a database transaction.");
        }

        var typeName = type.ToString();

        // Interpolated values become SQL parameters (@p0) — never pasted into the SQL text.
        var rows = await db.Database.SqlQuery<CounterRow>($"""
            UPDATE [DocumentCounters]
            SET [NextNumber] = [NextNumber] + 1
            OUTPUT deleted.[NextNumber] AS [Number], inserted.[Prefix] AS [Prefix], inserted.[PadLength] AS [PadLength]
            WHERE [DocumentType] = {typeName}
            """).ToListAsync(cancellationToken);

        var row = rows.SingleOrDefault()
            ?? throw new InvalidOperationException($"Document counter '{typeName}' is missing from the database.");

        return row.Prefix + row.Number.ToString().PadLeft(row.PadLength, '0');
    }

    private sealed class CounterRow
    {
        public long Number { get; set; }
        public string Prefix { get; set; } = string.Empty;
        public int PadLength { get; set; }
    }
}
