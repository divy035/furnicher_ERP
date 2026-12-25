using Furniture.Domain.Common;
using Furniture.Domain.Enums;

namespace Furniture.Domain.Entities;

/// <summary>
/// One change to an item's stock. Positive quantity = stock in, negative = stock out.
/// Immutable: corrections are new Adjustment movements.
/// </summary>
public class StockMovement : TenantEntity, ICreatedAudit, IImmutableEntity
{
    public Guid ItemId { get; set; }
    public Item Item { get; set; } = null!;

    public DateOnly MovementDate { get; set; }
    public StockMovementType MovementType { get; set; }

    /// <summary>Signed quantity: +in / −out. Never zero.</summary>
    public decimal Quantity { get; set; }

    public Guid? SaleId { get; set; }
    public Sale? Sale { get; set; }
    public Guid? SaleLineId { get; set; }
    public SaleLine? SaleLine { get; set; }

    public string? Reason { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
}
