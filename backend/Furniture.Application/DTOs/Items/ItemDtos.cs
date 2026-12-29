using Furniture.Application.DTOs.Common;
using Furniture.Domain.Enums;

namespace Furniture.Application.DTOs.Items;

// ---------------------------------------------------------------------------
// Requests
// ---------------------------------------------------------------------------

/// <summary>Editable item fields shared by create and update (validated by one shared validator).</summary>
public interface IItemProfileFields
{
    string Name { get; }
    Guid? CategoryId { get; }
    string? Description { get; }
    string Unit { get; }
    decimal SellingPrice { get; }
    decimal? CostPrice { get; }
}

/// <summary>
/// New item. The <b>code</b> (SKU) must be unique and cannot be changed later.
/// <para><b>tracksStock</b>: true for furniture counted in stock, false for a service
/// (delivery, installation) that has no stock. Fixed when created.</para>
/// <para><b>openingStock</b>: quantity already in the shop today (0 if none). It is recorded as a
/// stock movement, not typed into a stock field.</para>
/// <para><b>costPrice</b>: Admin only. Staff must leave it empty.</para>
/// </summary>
public sealed record CreateItemRequest(
    string Code,
    string Name,
    Guid? CategoryId,
    string? Description,
    string Unit,
    decimal SellingPrice,
    decimal? CostPrice,
    bool TracksStock = true,
    decimal OpeningStock = 0m) : IItemProfileFields;

/// <summary>
/// Change item details. Code, stock and tracksStock cannot be changed here — stock changes
/// only through stock movements.
/// <para><b>rowVersion</b>: the value from the last GET. If someone else changed the item in the
/// meantime (including its stock), the update is rejected (409) instead of overwriting.</para>
/// <para><b>costPrice</b>: Admin only (empty clears it). When Staff edit an item, the cost price is left as it is.</para>
/// </summary>
public sealed record UpdateItemRequest(
    string Name,
    Guid? CategoryId,
    string? Description,
    string Unit,
    decimal SellingPrice,
    decimal? CostPrice,
    string RowVersion) : IItemProfileFields;

/// <summary>Search, filter, sort and page the item list. All fields are optional.</summary>
public sealed class ItemListQuery
{
    /// <summary>Part of the item code, name or category name.</summary>
    public string? Search { get; set; }
    /// <summary>Where to look for <see cref="Search"/>: everywhere (default), or only the name, code or category.</summary>
    public ItemSearchField SearchIn { get; set; } = ItemSearchField.All;
    public Guid? CategoryId { get; set; }
    public ItemStatusFilter Status { get; set; } = ItemStatusFilter.Active;
    public ItemStockFilter Stock { get; set; } = ItemStockFilter.All;
    public ItemSortBy SortBy { get; set; } = ItemSortBy.Name;
    public SortDirection SortDirection { get; set; } = SortDirection.Asc;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public enum ItemStatusFilter { Active, Inactive, All }

public enum ItemSearchField { All, Name, Code, Category }

/// <summary>
/// InStock / OutOfStock only look at items that are counted in stock (not services).
/// NotTracked: only items that keep no stock (work / services), e.g. to bill a quotation.
/// </summary>
public enum ItemStockFilter { All, InStock, OutOfStock, NotTracked }

public enum ItemSortBy { Name, Code, Price, Stock, CreatedAt }

/// <summary>Add new stock to an item (for example a delivery from the supplier). Staff or Admin.</summary>
public sealed record ReceiveStockRequest(decimal Quantity, DateOnly? Date, string? Note);

/// <summary>
/// Correct the stock count (Admin only): damaged goods, a counting mistake, etc.
/// The reason is mandatory and permanent.
/// </summary>
public sealed record AdjustStockRequest(
    StockAdjustmentDirection? Direction,
    decimal Quantity,
    DateOnly? Date,
    string Reason);

public enum StockAdjustmentDirection
{
    /// <summary>More stock than the system shows.</summary>
    Increase,
    /// <summary>Less stock than the system shows.</summary>
    Decrease
}

/// <summary>Filters for an item's stock history. All optional; types can be repeated.</summary>
public sealed class StockMovementQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public List<StockMovementType>? Types { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
}

public sealed record CreateCategoryRequest(string Name);

public sealed record UpdateCategoryRequest(string Name);

// ---------------------------------------------------------------------------
// Responses
// ---------------------------------------------------------------------------

/// <summary>One row of the item list. costPrice is null unless the caller is an Admin.</summary>
public sealed record ItemListItem(
    Guid Id,
    string Code,
    string Name,
    Guid? CategoryId,
    string? CategoryName,
    string Unit,
    decimal SellingPrice,
    decimal? CostPrice,
    bool TracksStock,
    decimal CurrentStock,
    bool IsActive);

/// <summary>Full item. costPrice is null unless the caller is an Admin.</summary>
public sealed record ItemResponse(
    Guid Id,
    string Code,
    string Name,
    Guid? CategoryId,
    string? CategoryName,
    string? Description,
    string Unit,
    decimal SellingPrice,
    decimal? CostPrice,
    bool TracksStock,
    decimal CurrentStock,
    bool IsActive,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc,
    string RowVersion);

public sealed record CategoryResponse(Guid Id, string Name, bool IsActive, int ItemCount);

/// <summary>The result of receiving or adjusting stock.</summary>
public sealed record StockChangeResponse(
    Guid ItemId,
    string ItemCode,
    string ItemName,
    string Unit,
    Guid MovementId,
    StockMovementType MovementType,
    DateOnly Date,
    decimal QuantityChange,
    decimal CurrentStock);

/// <summary>
/// An item's stock history, oldest first, with the stock level after each movement.
/// Quantity is + for stock in and − for stock out.
/// </summary>
public sealed record StockHistoryResponse(
    StockItemSummary Item,
    PagedResult<StockMovementResponse> Movements);

public sealed record StockItemSummary(Guid Id, string Code, string Name, string Unit, bool TracksStock, decimal CurrentStock);

public sealed record StockMovementResponse(
    Guid Id,
    DateOnly Date,
    StockMovementType MovementType,
    decimal Quantity,
    decimal StockAfter,
    string? Reason,
    Guid? SaleId,
    DateTime CreatedAtUtc,
    string? CreatedBy);
