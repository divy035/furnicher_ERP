using Furniture.Application.Common;
using Furniture.Domain.Entities;
using Furniture.Domain.Ledger;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Shared ledger-writing rules, used by adjustments and reversals now, and by sales (Phase 6)
/// and payments (Phase 7) later, so every workflow posts to the khata the same way.
/// </summary>
public sealed class LedgerPoster(AppDbContext db)
{
    public const string ReversalUniqueIndex = "UX_LedgerEntries_ReversesEntry";
    private const int DescriptionMaxLength = 500;

    /// <summary>Current balance (Σ Debit − Σ Credit), calculated in the database.</summary>
    public Task<decimal> GetBalanceAsync(Guid customerId, CancellationToken cancellationToken) =>
        db.LedgerEntries
            .Where(e => e.CustomerId == customerId)
            .SumAsync(e => e.Debit - e.Credit, cancellationToken);

    /// <summary>
    /// Advance-payment policy (Settings → "Allow advance payments", on by default).
    /// When it is ON, a receipt larger than the amount due is accepted and the extra becomes an
    /// advance (negative balance, shown as "Advance"). When it is OFF, a receipt may not take the
    /// balance below ₹0.
    /// </summary>
    public async Task EnsureReceiptAllowedAsync(Guid customerId, decimal receiptAmount, CancellationToken cancellationToken)
    {
        var allowAdvance = await db.BusinessSettings.AsNoTracking()
            .Select(s => s.AllowAdvancePayments)
            .SingleAsync(cancellationToken);
        if (allowAdvance)
        {
            return;
        }

        var balance = await GetBalanceAsync(customerId, cancellationToken);
        if (balance - receiptAmount < 0)
        {
            throw new BusinessRuleException(
                $"Advance payments are switched off in Settings. This customer owes {Rupees.Format(Math.Max(balance, 0))}, " +
                $"so a receipt of {Rupees.Format(receiptAmount)} is not allowed.");
        }
    }

    /// <summary>
    /// Builds the equal-and-opposite entry that undoes <paramref name="original"/>.
    /// The original is never modified; the reversal points to it, and the database allows
    /// only ONE reversal per entry.
    /// </summary>
    public static LedgerEntry CreateReversal(LedgerEntry original, DateOnly reversalDate, string reason)
    {
        var label = original.ReferenceNumber ?? $"entry #{original.EntryNumber}";
        var description = $"Reversal of {label}: {reason}";

        return new LedgerEntry
        {
            CustomerId = original.CustomerId,
            EntryDate = reversalDate,
            EntryType = LedgerMath.ReversalTypeFor(original.EntryType),
            Debit = original.Credit,   // swap sides: a debit is undone by a credit...
            Credit = original.Debit,   // ...and a credit by a debit
            Description = description.Length <= DescriptionMaxLength ? description : description[..DescriptionMaxLength],
            ReferenceNumber = original.ReferenceNumber,
            ReversesEntryId = original.Id,
            Reason = reason,
            SaleId = original.SaleId,
            PaymentId = original.PaymentId
        };
    }
}
