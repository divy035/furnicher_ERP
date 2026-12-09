using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Items;

namespace Furniture.Application.Interfaces;

/// <summary>Furniture items and services. Stock is never set here — only through stock movements.</summary>
public interface IItemService
{
    Task<PagedResult<ItemListItem>> ListAsync(ItemListQuery query, CancellationToken cancellationToken);
    Task<ItemResponse> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<ItemResponse> CreateAsync(CreateItemRequest request, CancellationToken cancellationToken);
    Task<ItemResponse> UpdateAsync(Guid id, UpdateItemRequest request, CancellationToken cancellationToken);
    Task<ItemResponse> DeactivateAsync(Guid id, CancellationToken cancellationToken);
    Task<ItemResponse> ActivateAsync(Guid id, CancellationToken cancellationToken);
}

public interface IItemCategoryService
{
    Task<IReadOnlyList<CategoryResponse>> ListAsync(ItemStatusFilter status, CancellationToken cancellationToken);
    Task<CategoryResponse> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken);
    Task<CategoryResponse> RenameAsync(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken);
    Task<CategoryResponse> DeactivateAsync(Guid id, CancellationToken cancellationToken);
    Task<CategoryResponse> ActivateAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>
/// Stock changes. Every change is one immutable movement record, saved in the same database
/// transaction as the item's new stock level, so the two can never disagree.
/// </summary>
public interface IStockService
{
    Task<StockChangeResponse> ReceiveAsync(Guid itemId, ReceiveStockRequest request, CancellationToken cancellationToken);
    Task<StockChangeResponse> AdjustAsync(Guid itemId, AdjustStockRequest request, CancellationToken cancellationToken);
    Task<StockHistoryResponse> GetHistoryAsync(Guid itemId, StockMovementQuery query, CancellationToken cancellationToken);
}
