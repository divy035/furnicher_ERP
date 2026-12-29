using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Sales;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// Quotations (estimates) — Staff and Admin.
/// Sq. Ft. per line = L × W × D ÷ 1728 (or L × W ÷ 144 without depth) × Nangs, rounded to 2 decimals;
/// Amount = Sq. Ft. × Rate, rounded to the rupee. A quotation never changes the khata or stock,
/// so it can be edited (PUT). There is no DELETE.
/// </summary>
[ApiController]
[Route("api/v1/quotations")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class QuotationsController(IQuotationService quotations) : ControllerBase
{
    /// <summary>List quotations (newest first) with search, date filter and paging.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<QuotationListItem>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<PagedResult<QuotationListItem>> List([FromQuery] QuotationListQuery query, CancellationToken cancellationToken) =>
        quotations.ListAsync(query, cancellationToken);

    /// <summary>Get one quotation with its lines.</summary>
    /// <response code="404">Quotation not found.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(QuotationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<QuotationResponse> Get(Guid id, CancellationToken cancellationToken) =>
        quotations.GetAsync(id, cancellationToken);

    /// <summary>Create a quotation. The server calculates Sq. Ft., amounts and the grand total.</summary>
    /// <response code="201">Quotation created.</response>
    /// <response code="400">Invalid input. Nothing is saved.</response>
    [HttpPost]
    [ProducesResponseType(typeof(QuotationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create(SaveQuotationRequest request, CancellationToken cancellationToken)
    {
        var created = await quotations.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Edit a quotation: replaces the party details, all lines and terms. The number stays the same.</summary>
    /// <response code="400">Invalid input. Nothing is changed.</response>
    /// <response code="404">Quotation not found.</response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(QuotationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<QuotationResponse> Update(Guid id, SaveQuotationRequest request, CancellationToken cancellationToken) =>
        quotations.UpdateAsync(id, request, cancellationToken);

    /// <summary>
    /// Make an invoice from this quotation: same lines, same total. In one transaction it saves the invoice
    /// (linked to the quotation) and the customer's ledger charge. The work item must not keep stock.
    /// </summary>
    /// <response code="201">Invoice created; the body is the new invoice.</response>
    /// <response code="400">Invalid input, inactive customer, or an item that is inactive or keeps stock. Nothing is saved.</response>
    /// <response code="404">Quotation not found.</response>
    /// <response code="409"><c>already_invoiced</c>: the quotation already has an active invoice; <c>stale_data</c>: it was edited meanwhile.</response>
    [HttpPost("{id:guid}/invoice")]
    [ProducesResponseType(typeof(SaleResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> MakeInvoice(Guid id, ConvertQuotationRequest request, [FromServices] ISaleService sales,
        CancellationToken cancellationToken)
    {
        var invoice = await sales.CreateFromQuotationAsync(id, request, cancellationToken);
        return Created($"/api/v1/sales/{invoice.Id}", invoice);
    }
}
