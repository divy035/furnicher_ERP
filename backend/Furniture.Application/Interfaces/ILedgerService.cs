using Furniture.Application.DTOs.Ledger;

namespace Furniture.Application.Interfaces;

/// <summary>
/// The customer khata. Entries are only ever ADDED — never edited or deleted.
/// Mistakes are fixed with an adjustment or a reversal, both with a mandatory reason.
/// </summary>
public interface ILedgerService
{
    Task<CustomerLedgerResponse> GetLedgerAsync(Guid customerId, LedgerQuery query, CancellationToken cancellationToken);

    /// <summary>Balance now, or at the end of <paramref name="asOf"/>.</summary>
    Task<CustomerBalanceResponse> GetBalanceAsync(Guid customerId, DateOnly? asOf, CancellationToken cancellationToken);

    /// <summary>Adds a manual adjustment entry (Admin).</summary>
    Task<LedgerEntryResponse> AddAdjustmentAsync(Guid customerId, AdjustmentRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Reverses an opening-balance or adjustment entry (Admin). Sale and payment entries are
    /// reversed through "cancel invoice" / "reverse payment" (Phases 6–7), which also update
    /// the invoice, payment and stock records.
    /// </summary>
    Task<LedgerEntryResponse> ReverseEntryAsync(Guid customerId, Guid entryId, ReverseEntryRequest request,
        CancellationToken cancellationToken);
}
