using Furniture.Domain.Common;

namespace Furniture.Domain.Entities;

/// <summary>Furniture category, e.g. Sofa, Bed, Dining Table.</summary>
public class ItemCategory : TenantEntity, ICreatedAudit, IUpdatedAudit
{
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public Guid? UpdatedByUserId { get; set; }

    public ICollection<Item> Items { get; } = new List<Item>();
}

/// <summary>A furniture product or service that can be sold.</summary>
public class Item : TenantEntity, ICreatedAudit, IUpdatedAudit
{
    /// <summary>Unique item code / SKU.</summary>
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    public Guid? CategoryId { get; set; }
    public ItemCategory? Category { get; set; }

    public string? Description { get; set; }
    /// <summary>Unit of sale, e.g. "pcs", "set", "sq ft".</summary>
    public string Unit { get; set; } = "pcs";

    public decimal SellingPrice { get; set; }
    /// <summary>What the business paid. Visible to Admins only (it reveals the profit margin).</summary>
    public decimal? CostPrice { get; set; }

    /// <summary>
    /// True for furniture that is counted in stock. False for a service (delivery, installation,
    /// repair): it can be sold, but never has stock or stock movements. Fixed when the item is created.
    /// </summary>
    public bool TracksStock { get; set; } = true;

    /// <summary>
    /// Current stock. This is a running total that is ONLY changed together with a
    /// <see cref="StockMovement"/> in the same database transaction, so it always equals
    /// SUM(StockMovements.Quantity). It is never edited directly by users.
    /// </summary>
    public decimal CurrentStock { get; set; }

    public bool IsActive { get; set; } = true;
    public byte[] RowVersion { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }
    public Guid? CreatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public Guid? UpdatedByUserId { get; set; }

    public ICollection<StockMovement> StockMovements { get; } = new List<StockMovement>();
}
