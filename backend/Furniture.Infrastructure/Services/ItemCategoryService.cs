using Furniture.Application.Common;
using Furniture.Application.DTOs.Items;
using Furniture.Application.Interfaces;
using Furniture.Domain.Entities;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Furniture categories (Sofa, Bed, ...). Names are unique, ignoring capital letters.
/// Categories are deactivated, never deleted; an inactive category stays on its existing items
/// but cannot be chosen for new ones.
/// </summary>
public sealed class ItemCategoryService(AppDbContext db, IAuditLogger audit) : IItemCategoryService
{
    private const string AuditEntity = "ItemCategory";
    private const string NameIndex = "IX_ItemCategories_Name";

    public async Task<IReadOnlyList<CategoryResponse>> ListAsync(ItemStatusFilter status, CancellationToken cancellationToken)
    {
        var categories = db.ItemCategories.AsNoTracking();
        categories = status switch
        {
            ItemStatusFilter.Active => categories.Where(c => c.IsActive),
            ItemStatusFilter.Inactive => categories.Where(c => !c.IsActive),
            _ => categories
        };

        return await categories
            .OrderBy(c => c.Name)
            .Select(c => new CategoryResponse(c.Id, c.Name, c.IsActive, c.Items.Count))
            .ToListAsync(cancellationToken);
    }

    public async Task<CategoryResponse> CreateAsync(CreateCategoryRequest request, CancellationToken cancellationToken)
    {
        var name = TextInput.CleanLine(request.Name)!;
        await EnsureNameFreeAsync(name, excludeId: null, cancellationToken);

        var category = new ItemCategory { Name = name, IsActive = true };
        db.ItemCategories.Add(category);
        audit.Add("Category.Created", AuditEntity, category.Id.ToString(), $"Category '{name}' created.");
        await SaveAsync(name, cancellationToken);

        return await GetAsync(category.Id, cancellationToken);
    }

    public async Task<CategoryResponse> RenameAsync(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken)
    {
        var category = await FindAsync(id, cancellationToken);
        var name = TextInput.CleanLine(request.Name)!;
        if (name == category.Name)
        {
            return await GetAsync(id, cancellationToken);
        }

        await EnsureNameFreeAsync(name, id, cancellationToken);
        audit.Add("Category.Renamed", AuditEntity, id.ToString(), $"Category '{category.Name}' renamed to '{name}'.");
        category.Name = name;
        await SaveAsync(name, cancellationToken);

        return await GetAsync(id, cancellationToken);
    }

    public async Task<CategoryResponse> DeactivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var category = await FindAsync(id, cancellationToken);
        if (category.IsActive)
        {
            category.IsActive = false;
            audit.Add("Category.Deactivated", AuditEntity, id.ToString(), $"Category '{category.Name}' deactivated.");
            await SaveAsync(category.Name, cancellationToken);
        }
        return await GetAsync(id, cancellationToken);
    }

    public async Task<CategoryResponse> ActivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var category = await FindAsync(id, cancellationToken);
        if (!category.IsActive)
        {
            category.IsActive = true;
            audit.Add("Category.Activated", AuditEntity, id.ToString(), $"Category '{category.Name}' activated.");
            await SaveAsync(category.Name, cancellationToken);
        }
        return await GetAsync(id, cancellationToken);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<ItemCategory> FindAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ItemCategories.SingleOrDefaultAsync(c => c.Id == id, cancellationToken)
        ?? throw new NotFoundException("Category not found.");

    private async Task<CategoryResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.ItemCategories.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => new CategoryResponse(c.Id, c.Name, c.IsActive, c.Items.Count))
            .SingleAsync(cancellationToken);

    private async Task EnsureNameFreeAsync(string name, Guid? excludeId, CancellationToken cancellationToken)
    {
        // SQL Server compares text ignoring capital letters, so "sofa" matches "Sofa".
        if (await db.ItemCategories.AsNoTracking().AnyAsync(c => c.Name == name && c.Id != excludeId, cancellationToken))
        {
            throw DuplicateName(name);
        }
    }

    private async Task SaveAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(NameIndex))
        {
            throw DuplicateName(name);
        }
    }

    private static ConflictException DuplicateName(string name) =>
        new($"A category named '{name}' already exists.");
}
