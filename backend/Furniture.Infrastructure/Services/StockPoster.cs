using System.Data;
using Furniture.Application.Common;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Infrastructure.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>The item's stock after a change, and the movement record that was added for it.</summary>
public sealed record StockChange(decimal NewStock, StockMovement Movement);

/// <summary>
/// The ONLY way an existing item's stock changes. Used by stock receive/adjust now, and by
/// sales and cancellations in Phase 6, so every workflow follows the same rules.
///
/// How it stays correct when many people change stock at once:
///   One SQL statement changes the stock AND checks the "no negative stock" rule together
///   (UPDATE ... WHERE stock + change &gt;= 0 ... OUTPUT new stock). SQL Server locks the item
///   row for that statement, so two sales can never both take the last unit. The movement
///   record is added to the same unit of work, so the new stock and its movement are saved
///   together — CurrentStock always equals the sum of the item's movements.
///
/// MUST be called inside a transaction (db.Database.BeginTransactionAsync); the caller saves.
/// </summary>
public sealed class StockPoster(AppDbContext db)
{
    /// <summary>
    /// Changes stock by <paramref name="quantity"/> (+ in, − out) and adds the movement record.
    /// Returns the item's new stock. Throws a friendly error if the item is a service, does not
    /// exist, or would go below zero while "Allow negative stock" is off in Settings.
    /// </summary>
    public async Task<StockChange> ApplyAsync(
        Guid itemId, decimal quantity, StockMovementType type, DateOnly date, string? reason,
        Guid? saleId = null, Guid? saleLineId = null, CancellationToken cancellationToken = default)
    {
        if (quantity == 0)
        {
            throw new InvalidOperationException("A stock movement cannot be zero.");
        }
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Stock must be changed inside a database transaction.");
        }

        var allowNegative = await db.BusinessSettings.AsNoTracking()
            .Select(s => s.AllowNegativeStock)
            .SingleAsync(cancellationToken);
        // Raw SQL is not covered by the tenant query filter: the tenant is checked in the WHERE explicitly.
        var tenantId = db.CurrentTenantId ?? throw new InvalidOperationException("Stock changes need a business (tenant).");

        // Explicit decimal(18,3): a raw-SQL decimal parameter would otherwise default to 2 decimals
        // and silently round 12.375 to 12.38.
        var newStock = await db.Database.SqlQueryRaw<decimal>(
            """
            UPDATE [Items]
            SET [CurrentStock] = [CurrentStock] + @quantity
            OUTPUT inserted.[CurrentStock] AS [Value]
            WHERE [Id] = @itemId
              AND [TenantId] = @tenantId
              AND [TracksStock] = 1
              AND (@allowNegative = 1 OR [CurrentStock] + @quantity >= 0)
            """,
            new SqlParameter("@quantity", SqlDbType.Decimal) { Precision = 18, Scale = 3, Value = quantity },
            new SqlParameter("@itemId", SqlDbType.UniqueIdentifier) { Value = itemId },
            new SqlParameter("@tenantId", SqlDbType.UniqueIdentifier) { Value = tenantId },
            new SqlParameter("@allowNegative", SqlDbType.Bit) { Value = allowNegative })
            .ToListAsync(cancellationToken);

        if (newStock.Count == 0)
        {
            throw await ExplainRejectionAsync(itemId, quantity, cancellationToken);
        }

        var movement = NewMovement(itemId, quantity, type, date, reason, saleId, saleLineId);
        db.StockMovements.Add(movement);
        return new StockChange(newStock[0], movement);
    }

    /// <summary>A movement record. Also used when an item is created with opening stock.</summary>
    public static StockMovement NewMovement(
        Guid itemId, decimal quantity, StockMovementType type, DateOnly date, string? reason,
        Guid? saleId = null, Guid? saleLineId = null) => new()
    {
        ItemId = itemId,
        MovementDate = date,
        MovementType = type,
        Quantity = quantity,
        Reason = reason,
        SaleId = saleId,
        SaleLineId = saleLineId
    };

    private async Task<AppException> ExplainRejectionAsync(Guid itemId, decimal quantity, CancellationToken cancellationToken)
    {
        var item = await db.Items.AsNoTracking()
            .Where(i => i.Id == itemId)
            .Select(i => new { i.Name, i.Code, i.Unit, i.CurrentStock, i.TracksStock })
            .SingleOrDefaultAsync(cancellationToken);

        if (item is null)
        {
            return new NotFoundException("Item not found.");
        }
        if (!item.TracksStock)
        {
            return new BusinessRuleException(
                $"{item.Name} ({item.Code}) is a service, so it has no stock to change.");
        }
        return new BusinessRuleException(
            $"Not enough stock. {item.Name} ({item.Code}) has {ItemRules.FormatQuantity(item.CurrentStock)} {item.Unit} " +
            $"in stock, so {ItemRules.FormatQuantity(Math.Abs(quantity))} {item.Unit} cannot be taken out. " +
            "(Negative stock is switched off in Settings.)");
    }
}
