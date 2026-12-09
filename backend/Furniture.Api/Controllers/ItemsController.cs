using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Items;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// Furniture items and services, and their stock.
/// Staff and Admin: list, view, create, edit, receive stock, view stock history.
/// Admin only: deactivate/activate, correct stock (adjust), see or set the cost price.
/// Stock can never be typed into an item: it changes only through stock movements.
/// </summary>
[ApiController]
[Route("api/v1/items")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class ItemsController(IItemService items, IStockService stock) : ControllerBase
{
    /// <summary>List items with search, filters, sorting and paging.</summary>
    /// <remarks>
    /// Examples: <c>?search=sofa</c>, <c>?categoryId=…</c>, <c>?stock=OutOfStock</c>,
    /// <c>?status=All&amp;sortBy=Price&amp;sortDirection=Desc&amp;page=2&amp;pageSize=50</c>.
    /// Default: active items, sorted by name, 20 per page (max 100). costPrice is null for Staff.
    /// </remarks>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ItemListItem>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<PagedResult<ItemListItem>> List([FromQuery] ItemListQuery query, CancellationToken cancellationToken) =>
        items.ListAsync(query, cancellationToken);

    /// <summary>Get one item. costPrice is null for Staff.</summary>
    /// <response code="404">Item not found.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<ItemResponse> Get(Guid id, CancellationToken cancellationToken) =>
        items.GetAsync(id, cancellationToken);

    /// <summary>Create an item. The code (SKU) must be unique. Optional opening stock becomes a stock movement.</summary>
    /// <response code="201">Created.</response>
    /// <response code="400">Invalid input.</response>
    /// <response code="403">Staff tried to set a cost price (Admin only).</response>
    /// <response code="409">The code is already used by another item.</response>
    [HttpPost]
    [ProducesResponseType(typeof(ItemResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateItemRequest request, CancellationToken cancellationToken)
    {
        var created = await items.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Edit name, category, description, unit and prices. Send the rowVersion from the last GET.</summary>
    /// <response code="404">Item not found.</response>
    /// <response code="403">Staff tried to set a cost price (Admin only).</response>
    /// <response code="409">Someone else changed the item first (reload and retry).</response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<ItemResponse> Update(Guid id, UpdateItemRequest request, CancellationToken cancellationToken) =>
        items.UpdateAsync(id, request, cancellationToken);

    /// <summary>Deactivate an item (Admin only). Its history is kept; it can no longer be sold.</summary>
    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(ItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<ItemResponse> Deactivate(Guid id, CancellationToken cancellationToken) =>
        items.DeactivateAsync(id, cancellationToken);

    /// <summary>Re-activate an item (Admin only).</summary>
    [HttpPost("{id:guid}/activate")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(ItemResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<ItemResponse> Activate(Guid id, CancellationToken cancellationToken) =>
        items.ActivateAsync(id, cancellationToken);

    /// <summary>Receive stock, for example a delivery from the supplier (Staff or Admin).</summary>
    /// <response code="201">Stock added; the response shows the new stock.</response>
    /// <response code="400">Invalid quantity/date, or the item is a service.</response>
    /// <response code="404">Item not found.</response>
    [HttpPost("{id:guid}/stock/receive")]
    [ProducesResponseType(typeof(StockChangeResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Receive(Guid id, ReceiveStockRequest request, CancellationToken cancellationToken)
    {
        var result = await stock.ReceiveAsync(id, request, cancellationToken);
        return CreatedAtAction(nameof(GetStockMovements), new { id }, result);
    }

    /// <summary>
    /// Correct the stock count (Admin only): damaged goods, a counting mistake. The reason is mandatory.
    /// A decrease that would take stock below zero is rejected unless "Allow negative stock" is on in Settings.
    /// </summary>
    /// <response code="201">Stock corrected; the response shows the new stock.</response>
    /// <response code="400">Invalid input, a service item, or not enough stock.</response>
    /// <response code="404">Item not found.</response>
    [HttpPost("{id:guid}/stock/adjust")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(StockChangeResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Adjust(Guid id, AdjustStockRequest request, CancellationToken cancellationToken)
    {
        var result = await stock.AdjustAsync(id, request, cancellationToken);
        return CreatedAtAction(nameof(GetStockMovements), new { id }, result);
    }

    /// <summary>An item's stock history, oldest first, with the stock after each movement.</summary>
    /// <remarks>Filters: <c>from</c>, <c>to</c> (yyyy-MM-dd), <c>types</c> (repeat it), <c>page</c>, <c>pageSize</c> (max 500).</remarks>
    /// <response code="404">Item not found.</response>
    [HttpGet("{id:guid}/stock/movements")]
    [ProducesResponseType(typeof(StockHistoryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<StockHistoryResponse> GetStockMovements(Guid id, [FromQuery] StockMovementQuery query,
        CancellationToken cancellationToken) =>
        stock.GetHistoryAsync(id, query, cancellationToken);
}
