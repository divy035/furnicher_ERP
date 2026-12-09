using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Sales;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// Sales invoices.
/// Staff and Admin: list, view, create. Admin only: cancel.
/// Creating an invoice adds the customer's ledger charge and reduces stock in the same
/// transaction. Invoices are cancelled, never deleted; there is no PUT or DELETE.
/// </summary>
[ApiController]
[Route("api/v1/sales")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class SalesController(ISaleService sales) : ControllerBase
{
    /// <summary>List invoices (newest first) with search, filters and paging.</summary>
    /// <remarks>
    /// Examples: <c>?search=INV-000012</c>, <c>?customerId=…</c>, <c>?status=Cancelled</c>,
    /// <c>?from=2026-04-01&amp;to=2026-04-30</c>. Default: all statuses, 20 per page (max 100).
    /// </remarks>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<SaleListItem>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<PagedResult<SaleListItem>> List([FromQuery] SaleListQuery query, CancellationToken cancellationToken) =>
        sales.ListAsync(query, cancellationToken);

    /// <summary>Get one invoice with its lines. Item names are the ones copied when the sale was made.</summary>
    /// <response code="404">Invoice not found.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(SaleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<SaleResponse> Get(Guid id, CancellationToken cancellationToken) =>
        sales.GetAsync(id, cancellationToken);

    /// <summary>
    /// Create an invoice. The server calculates all totals. In one transaction it saves the invoice,
    /// adds the customer's ledger charge and reduces stock.
    /// </summary>
    /// <remarks>
    /// Send a new <c>clientRequestId</c> (a GUID) with each invoice. If the same request is sent
    /// again, you get <b>200</b> with the original invoice instead of a second one.
    /// </remarks>
    /// <response code="201">Invoice created.</response>
    /// <response code="200">This clientRequestId was already used: the original invoice is returned.</response>
    /// <response code="400">Invalid input, inactive customer or item, or not enough stock. Nothing is saved.</response>
    /// <response code="409">The clientRequestId was already used for a different invoice.</response>
    [HttpPost]
    [ProducesResponseType(typeof(SaleResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(SaleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreateSaleRequest request, CancellationToken cancellationToken)
    {
        var result = await sales.CreateAsync(request, cancellationToken);
        return result.AlreadyExisted
            ? Ok(result.Sale)
            : CreatedAtAction(nameof(Get), new { id = result.Sale.Id }, result.Sale);
    }

    /// <summary>
    /// Cancel an invoice (Admin only). Adds an equal, opposite ledger credit and puts the stock back.
    /// The reason is mandatory. Nothing is deleted.
    /// </summary>
    /// <response code="400">No reason, date before the invoice, or the customer is inactive.</response>
    /// <response code="404">Invoice not found.</response>
    /// <response code="409">The invoice is already cancelled.</response>
    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(SaleResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<SaleResponse> Cancel(Guid id, CancelSaleRequest request, CancellationToken cancellationToken) =>
        sales.CancelAsync(id, request, cancellationToken);
}
