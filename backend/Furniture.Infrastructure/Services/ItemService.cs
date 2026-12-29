using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Items;
using Furniture.Application.Interfaces;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Furniture items and services.
///
/// - The code (SKU) is unique (checked here and by the database) and cannot change after creation.
/// - Stock is never edited. An item is created with optional opening stock, which is recorded as an
///   "OpeningStock" movement in the same transaction; after that, stock changes only through
///   <see cref="StockPoster"/>.
/// - Cost price is Admin-only: Staff never see it and cannot set it.
/// - Items are deactivated, never deleted, so old invoices keep their item.
/// </summary>
public sealed class ItemService(
    AppDbContext db,
    IAuditLogger audit,
    ICurrentUser currentUser,
    TimeProvider clock) : IItemService
{
    private const string AuditEntity = "Item";
    private const string CodeIndex = "IX_Items_Code";

    // ---------------------------------------------------------------- queries

    public async Task<PagedResult<ItemListItem>> ListAsync(ItemListQuery query, CancellationToken cancellationToken)
    {
        var items = db.Items.AsNoTracking();

        items = query.Status switch
        {
            ItemStatusFilter.Active => items.Where(i => i.IsActive),
            ItemStatusFilter.Inactive => items.Where(i => !i.IsActive),
            _ => items
        };

        if (query.CategoryId is { } categoryId)
        {
            items = items.Where(i => i.CategoryId == categoryId);
        }

        items = query.Stock switch
        {
            ItemStockFilter.InStock => items.Where(i => i.TracksStock && i.CurrentStock > 0),
            ItemStockFilter.OutOfStock => items.Where(i => i.TracksStock && i.CurrentStock <= 0),
            ItemStockFilter.NotTracked => items.Where(i => !i.TracksStock),
            _ => items
        };

        var term = TextInput.CleanLine(query.Search);
        if (term is not null)
        {
            // EF Core sends the term as a parameter and escapes LIKE wildcards, so this is
            // injection-safe and a search for "%" does not match everything.
            items = query.SearchIn switch
            {
                ItemSearchField.Name => items.Where(i => i.Name.Contains(term)),
                ItemSearchField.Code => items.Where(i => i.Code.Contains(term)),
                ItemSearchField.Category => items.Where(i => i.Category != null && i.Category.Name.Contains(term)),
                _ => items.Where(i =>
                    i.Name.Contains(term) || i.Code.Contains(term) ||
                    (i.Category != null && i.Category.Name.Contains(term))),
            };
        }

        var totalCount = await items.CountAsync(cancellationToken);

        var desc = query.SortDirection == SortDirection.Desc;
        // Code is the final tie-breaker so paging is stable.
        items = query.SortBy switch
        {
            ItemSortBy.Code => desc ? items.OrderByDescending(i => i.Code) : items.OrderBy(i => i.Code),
            ItemSortBy.Price => desc
                ? items.OrderByDescending(i => i.SellingPrice).ThenBy(i => i.Code)
                : items.OrderBy(i => i.SellingPrice).ThenBy(i => i.Code),
            ItemSortBy.Stock => desc
                ? items.OrderByDescending(i => i.CurrentStock).ThenBy(i => i.Code)
                : items.OrderBy(i => i.CurrentStock).ThenBy(i => i.Code),
            ItemSortBy.CreatedAt => desc
                ? items.OrderByDescending(i => i.CreatedAtUtc).ThenBy(i => i.Code)
                : items.OrderBy(i => i.CreatedAtUtc).ThenBy(i => i.Code),
            _ => desc
                ? items.OrderByDescending(i => i.Name).ThenBy(i => i.Code)
                : items.OrderBy(i => i.Name).ThenBy(i => i.Code)
        };

        var showCost = currentUser.IsAdmin;
        var page = await items
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(i => new ItemListItem(
                i.Id, i.Code, i.Name, i.CategoryId, i.Category != null ? i.Category.Name : null,
                i.Unit, i.SellingPrice,
                showCost ? i.CostPrice : null, // Staff never receive the cost price
                i.TracksStock, i.CurrentStock, i.IsActive))
            .ToListAsync(cancellationToken);

        return new PagedResult<ItemListItem>(page, query.Page, query.PageSize, totalCount);
    }

    public Task<ItemResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        BuildResponseAsync(id, cancellationToken);

    // ---------------------------------------------------------------- commands

    public async Task<ItemResponse> CreateAsync(CreateItemRequest request, CancellationToken cancellationToken)
    {
        if (request.CostPrice is not null && !currentUser.IsAdmin)
        {
            throw CostPriceAdminOnly();
        }

        var code = ItemRules.NormalizeCode(request.Code);
        var name = TextInput.CleanLine(request.Name)!;
        var unit = ItemRules.NormalizeUnit(request.Unit)!;

        await EnsureCodeFreeAsync(code, cancellationToken);
        await EnsureCategoryUsableAsync(request.CategoryId, currentCategoryId: null, cancellationToken);

        // Item, opening-stock movement and audit record are saved together: all or nothing.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var item = new Item
        {
            Code = code,
            Name = name,
            CategoryId = request.CategoryId,
            Description = TextInput.CleanMultiline(request.Description),
            Unit = unit,
            SellingPrice = request.SellingPrice,
            CostPrice = request.CostPrice,
            TracksStock = request.TracksStock,
            CurrentStock = request.TracksStock ? request.OpeningStock : 0m,
            IsActive = true
        };
        db.Items.Add(item);

        if (request.TracksStock && request.OpeningStock > 0)
        {
            db.StockMovements.Add(StockPoster.NewMovement(
                item.Id, request.OpeningStock, StockMovementType.OpeningStock,
                BusinessDate.Today(clock), "Opening stock when the item was added"));
        }

        audit.Add("Item.Created", AuditEntity, item.Id.ToString(),
            $"Item {item.Code} '{item.Name}' created: {(item.TracksStock ? "stock item" : "service")}, " +
            $"price {Rupees.Format(item.SellingPrice)} per {item.Unit}" +
            (request.OpeningStock > 0 && item.TracksStock ? $", opening stock {ItemRules.FormatQuantity(request.OpeningStock)}." : "."));

        await SaveAsync(code, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await BuildResponseAsync(item.Id, cancellationToken);
    }

    public async Task<ItemResponse> UpdateAsync(Guid id, UpdateItemRequest request, CancellationToken cancellationToken)
    {
        if (request.CostPrice is not null && !currentUser.IsAdmin)
        {
            throw CostPriceAdminOnly();
        }

        var item = await FindAsync(id, cancellationToken);

        // Optimistic concurrency: the client must send the rowVersion it last saw.
        var expectedVersion = Convert.FromBase64String(request.RowVersion);
        if (!item.RowVersion.AsSpan().SequenceEqual(expectedVersion))
        {
            throw ChangedBySomeoneElse();
        }
        db.Entry(item).Property(i => i.RowVersion).OriginalValue = expectedVersion;

        var name = TextInput.CleanLine(request.Name)!;
        var unit = ItemRules.NormalizeUnit(request.Unit)!;
        var description = TextInput.CleanMultiline(request.Description);

        await EnsureCategoryUsableAsync(request.CategoryId, item.CategoryId, cancellationToken);

        var changes = new List<string>();
        if (name != item.Name) changes.Add($"name '{item.Name}' → '{name}'");
        if (unit != item.Unit) changes.Add($"unit '{item.Unit}' → '{unit}'");
        if (request.SellingPrice != item.SellingPrice)
            changes.Add($"selling price {Rupees.Format(item.SellingPrice)} → {Rupees.Format(request.SellingPrice)}");
        if (request.CategoryId != item.CategoryId) changes.Add("category");
        if (description != item.Description) changes.Add("description");

        // Only an Admin can see or change the cost price; Staff edits leave it untouched.
        var costChanged = currentUser.IsAdmin && request.CostPrice != item.CostPrice;
        if (costChanged) changes.Add("cost price");

        if (changes.Count == 0)
        {
            return await BuildResponseAsync(id, cancellationToken);
        }

        item.Name = name;
        item.Unit = unit;
        item.SellingPrice = request.SellingPrice;
        item.CategoryId = request.CategoryId;
        item.Description = description;
        if (costChanged)
        {
            item.CostPrice = request.CostPrice;
        }

        audit.Add("Item.Updated", AuditEntity, item.Id.ToString(),
            $"Item {item.Code} updated: {string.Join("; ", changes)}.");

        await SaveAsync(item.Code, cancellationToken);
        return await BuildResponseAsync(id, cancellationToken);
    }

    public async Task<ItemResponse> DeactivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await FindAsync(id, cancellationToken);
        if (!item.IsActive)
        {
            return await BuildResponseAsync(id, cancellationToken);
        }

        item.IsActive = false;
        audit.Add("Item.Deactivated", AuditEntity, item.Id.ToString(),
            $"Item {item.Code} '{item.Name}' deactivated (stock {ItemRules.FormatQuantity(item.CurrentStock)} {item.Unit}).");
        await SaveAsync(item.Code, cancellationToken);
        return await BuildResponseAsync(id, cancellationToken);
    }

    public async Task<ItemResponse> ActivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var item = await FindAsync(id, cancellationToken);
        if (item.IsActive)
        {
            return await BuildResponseAsync(id, cancellationToken);
        }

        item.IsActive = true;
        audit.Add("Item.Activated", AuditEntity, item.Id.ToString(),
            $"Item {item.Code} '{item.Name}' activated.");
        await SaveAsync(item.Code, cancellationToken);
        return await BuildResponseAsync(id, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<Item> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Items.SingleOrDefaultAsync(i => i.Id == id, cancellationToken)
        ?? throw new NotFoundException("Item not found.");

    private async Task EnsureCodeFreeAsync(string code, CancellationToken cancellationToken)
    {
        var existing = await db.Items.AsNoTracking()
            .Where(i => i.Code == code)
            .Select(i => new { i.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            throw DuplicateCode(code, existing.Name);
        }
    }

    /// <summary>A new category must exist and be active. Keeping an item's current (even inactive) category is fine.</summary>
    private async Task EnsureCategoryUsableAsync(Guid? categoryId, Guid? currentCategoryId, CancellationToken cancellationToken)
    {
        if (categoryId is null || categoryId == currentCategoryId)
        {
            return;
        }

        var category = await db.ItemCategories.AsNoTracking()
            .Where(c => c.Id == categoryId)
            .Select(c => new { c.IsActive })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new RequestValidationException("categoryId", "Category not found.");
        if (!category.IsActive)
        {
            throw new RequestValidationException("categoryId", "This category is inactive. Choose an active category.");
        }
    }

    private async Task<ItemResponse> BuildResponseAsync(Guid id, CancellationToken cancellationToken)
    {
        var i = await db.Items.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { Item = x, CategoryName = x.Category != null ? x.Category.Name : null })
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("Item not found.");

        var item = i.Item;
        return new ItemResponse(
            item.Id, item.Code, item.Name, item.CategoryId, i.CategoryName, item.Description, item.Unit,
            item.SellingPrice,
            currentUser.IsAdmin ? item.CostPrice : null,
            item.TracksStock, item.CurrentStock, item.IsActive,
            item.CreatedAtUtc, item.UpdatedAtUtc, Convert.ToBase64String(item.RowVersion));
    }

    /// <summary>Saves, turning expected database conflicts into friendly 409 responses.</summary>
    private async Task SaveAsync(string code, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw ChangedBySomeoneElse();
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(CodeIndex))
        {
            throw DuplicateCode(code, existingName: null); // two people used the same code at the same moment
        }
    }

    private static ConflictException DuplicateCode(string code, string? existingName) =>
        new(existingName is null
            ? $"Item code {code} is already used by another item. Choose a different code."
            : $"Item code {code} is already used by '{existingName}'. Choose a different code.");

    private static ConflictException ChangedBySomeoneElse() =>
        new("This item was changed by someone else (or its stock changed) after you opened it. Reload the item and try again.")
        {
            Code = ErrorCodes.ChangedByAnotherUser
        };

    private static ForbiddenException CostPriceAdminOnly() =>
        new("Only an Admin can set the cost price. Leave costPrice empty.");
}
