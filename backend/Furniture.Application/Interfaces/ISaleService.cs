using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Sales;

namespace Furniture.Application.Interfaces;

/// <summary>
/// Sales invoices. Creating one saves the invoice, its lines, the customer's ledger charge and the
/// stock reductions in ONE database transaction, so either everything is recorded or nothing is.
/// An invoice is cancelled (with reversing ledger and stock entries), never deleted.
/// </summary>
public interface ISaleService
{
    Task<PagedResult<SaleListItem>> ListAsync(SaleListQuery query, CancellationToken cancellationToken);
    Task<SaleResponse> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<CreateSaleResult> CreateAsync(CreateSaleRequest request, CancellationToken cancellationToken);
    Task<SaleResponse> CancelAsync(Guid id, CancelSaleRequest request, CancellationToken cancellationToken);
}
