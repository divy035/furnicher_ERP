using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Items;
using Furniture.Application.Interfaces;
using Furniture.Domain.Enums;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Receiving stock (Staff or Admin) and correcting stock (Admin only, reason required), plus the
/// stock history. Both changes go through <see cref="StockPoster"/>, so the new stock level, the
/// movement record and the audit record are saved in one transaction.
/// </summary>
public sealed class StockService(
    AppDbContext db,
    StockPoster poster,
    IAuditLogger audit,
    TimeProvider clock) : IStockService
{
    private const string AuditEntity = "Item";

    public async Task<StockChangeResponse> ReceiveAsync(Guid itemId, ReceiveStockRequest request,
        CancellationToken cancellationToken)
    {
        var note = TextInput.CleanLine(request.Note);
        var reason = note is null ? "Stock received" : $"Stock received: {note}";
        return await ChangeAsync(itemId, request.Quantity, StockMovementType.StockIn,
            request.Date, reason, "Stock.Received", cancellationToken);
    }

    public async Task<StockChangeResponse> AdjustAsync(Guid itemId, AdjustStockRequest request,
        CancellationToken cancellationToken)
    {
        var reason = TextInput.CleanLine(request.Reason)!;
        var signed = request.Direction == StockAdjustmentDirection.Increase ? request.Quantity : -request.Quantity;
        return await ChangeAsync(itemId, signed, StockMovementType.Adjustment,
            request.Date, reason, "Stock.Adjusted", cancellationToken);
    }

    public async Task<StockHistoryResponse> GetHistoryAsync(Guid itemId, StockMovementQuery query,
        CancellationToken cancellationToken)
    {
        var item = await db.Items.AsNoTracking()
            .Where(i => i.Id == itemId)
            .Select(i => new StockItemSummary(i.Id, i.Code, i.Name, i.Unit, i.TracksStock, i.CurrentStock))
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Item not found.");

        // Oldest first: by movement date, then the moment it was recorded.
        var movements = await db.StockMovements.AsNoTracking()
            .Where(m => m.ItemId == itemId)
            .OrderBy(m => m.MovementDate).ThenBy(m => m.CreatedAtUtc).ThenBy(m => m.Id)
            .ToListAsync(cancellationToken);

        var userIds = movements.Where(m => m.CreatedByUserId.HasValue).Select(m => m.CreatedByUserId!.Value).Distinct().ToList();
        var userNames = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.UserName })
            .ToDictionaryAsync(u => u.Id, u => u.UserName, cancellationToken);

        var running = 0m;
        var rows = new List<StockMovementResponse>(movements.Count);
        foreach (var m in movements)
        {
            running += m.Quantity;
            rows.Add(new StockMovementResponse(
                m.Id, m.MovementDate, m.MovementType, m.Quantity, running, m.Reason, m.SaleId, m.CreatedAtUtc,
                m.CreatedByUserId is { } uid ? userNames.GetValueOrDefault(uid) : null));
        }

        var types = query.Types is { Count: > 0 } ? query.Types.ToHashSet() : null;
        var shown = rows.Where(r =>
            (query.From is null || r.Date >= query.From) &&
            (query.To is null || r.Date <= query.To) &&
            (types is null || types.Contains(r.MovementType))).ToList();

        var page = shown.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList();
        return new StockHistoryResponse(item,
            new PagedResult<StockMovementResponse>(page, query.Page, query.PageSize, shown.Count));
    }

    // ---------------------------------------------------------------- helpers

    private async Task<StockChangeResponse> ChangeAsync(Guid itemId, decimal signedQuantity, StockMovementType type,
        DateOnly? date, string reason, string auditAction, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var item = await db.Items.AsNoTracking()
            .Where(i => i.Id == itemId)
            .Select(i => new { i.Id, i.Code, i.Name, i.Unit, i.TracksStock })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Item not found.");

        var movementDate = date ?? BusinessDate.Today(clock);
        var change = await poster.ApplyAsync(itemId, signedQuantity, type, movementDate, reason,
            cancellationToken: cancellationToken);

        audit.Add(auditAction, AuditEntity, itemId.ToString(),
            $"{item.Code} '{item.Name}': {(signedQuantity > 0 ? "+" : "−")}{ItemRules.FormatQuantity(Math.Abs(signedQuantity))} {item.Unit} " +
            $"on {movementDate:yyyy-MM-dd}, stock now {ItemRules.FormatQuantity(change.NewStock)}. " +
            $"Reason: {reason} (movement {change.Movement.Id}).");

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new StockChangeResponse(item.Id, item.Code, item.Name, item.Unit, change.Movement.Id, type,
            movementDate, signedQuantity, change.NewStock);
    }
}
