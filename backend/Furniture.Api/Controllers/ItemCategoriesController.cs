using Furniture.Application.Common;
using Furniture.Application.DTOs.Items;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// Furniture categories (Sofa, Bed, ...).
/// Staff and Admin: list, create. Admin only: rename, deactivate, activate. Categories are never deleted.
/// </summary>
[ApiController]
[Route("api/v1/item-categories")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class ItemCategoriesController(IItemCategoryService categories) : ControllerBase
{
    /// <summary>List categories with how many items each has. Default: active only (<c>?status=All</c> for everything).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<CategoryResponse>), StatusCodes.Status200OK)]
    public Task<IReadOnlyList<CategoryResponse>> List([FromQuery] ItemStatusFilter status, CancellationToken cancellationToken) =>
        categories.ListAsync(status, cancellationToken);

    /// <summary>Create a category. Names are unique (capital letters ignored).</summary>
    /// <response code="201">Created.</response>
    /// <response code="409">A category with this name already exists.</response>
    [HttpPost]
    [ProducesResponseType(typeof(CategoryResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateCategoryRequest request, CancellationToken cancellationToken)
    {
        var created = await categories.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(List), new { status = ItemStatusFilter.All }, created);
    }

    /// <summary>Rename a category (Admin only).</summary>
    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(CategoryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<CategoryResponse> Rename(Guid id, UpdateCategoryRequest request, CancellationToken cancellationToken) =>
        categories.RenameAsync(id, request, cancellationToken);

    /// <summary>Deactivate a category (Admin only). Existing items keep it; new items cannot use it.</summary>
    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(CategoryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<CategoryResponse> Deactivate(Guid id, CancellationToken cancellationToken) =>
        categories.DeactivateAsync(id, cancellationToken);

    /// <summary>Re-activate a category (Admin only).</summary>
    [HttpPost("{id:guid}/activate")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(CategoryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<CategoryResponse> Activate(Guid id, CancellationToken cancellationToken) =>
        categories.ActivateAsync(id, cancellationToken);
}
