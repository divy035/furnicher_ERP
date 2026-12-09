using Furniture.Application.Common;
using Furniture.Application.DTOs.Ledger;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// A customer's khata (ledger).
/// Staff and Admin: view the khata and balance.
/// Admin only: add an adjustment or reverse an entry (both need a reason).
/// Ledger entries can never be edited or deleted — there is no PUT or DELETE here on purpose.
/// </summary>
[ApiController]
[Route("api/v1/customers/{customerId:guid}")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class CustomerLedgerController(ILedgerService ledger) : ControllerBase
{
    /// <summary>The customer's khata: entries in date order with a running balance after each one.</summary>
    /// <remarks>
    /// Filters (all optional): <c>from</c>, <c>to</c> (yyyy-MM-dd, inclusive), <c>types</c>
    /// (repeat: <c>types=Sale&amp;types=Payment</c>), <c>page</c>, <c>pageSize</c> (default 100, max 500).
    /// The running balance is always the true balance after each entry, even when rows are filtered out.
    /// </remarks>
    /// <response code="404">Customer not found.</response>
    [HttpGet("ledger")]
    [ProducesResponseType(typeof(CustomerLedgerResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<CustomerLedgerResponse> GetLedger(Guid customerId, [FromQuery] LedgerQuery query,
        CancellationToken cancellationToken) =>
        ledger.GetLedgerAsync(customerId, query, cancellationToken);

    /// <summary>The customer's balance now, or at the end of <c>asOf</c> (yyyy-MM-dd).</summary>
    /// <response code="404">Customer not found.</response>
    [HttpGet("balance")]
    [ProducesResponseType(typeof(CustomerBalanceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<CustomerBalanceResponse> GetBalance(Guid customerId, [FromQuery] DateOnly? asOf,
        CancellationToken cancellationToken) =>
        ledger.GetBalanceAsync(customerId, asOf, cancellationToken);

    /// <summary>Add a manual adjustment (Admin only). Reason required. Reference ADJ-000001 is generated.</summary>
    /// <response code="201">Adjustment added.</response>
    /// <response code="400">Invalid input, or the customer is inactive.</response>
    /// <response code="404">Customer not found.</response>
    [HttpPost("ledger/adjustments")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(LedgerEntryResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddAdjustment(Guid customerId, AdjustmentRequest request,
        CancellationToken cancellationToken)
    {
        var entry = await ledger.AddAdjustmentAsync(customerId, request, cancellationToken);
        return CreatedAtAction(nameof(GetLedger), new { customerId }, entry);
    }

    /// <summary>
    /// Reverse an opening-balance or adjustment entry (Admin only). Adds an equal and opposite
    /// entry; the original stays in the khata. Sale and payment entries are reversed from
    /// Sales / Payments instead.
    /// </summary>
    /// <response code="201">Reversal entry added.</response>
    /// <response code="400">Reason missing, entry type cannot be reversed here, date invalid, or customer inactive.</response>
    /// <response code="404">Customer or entry not found.</response>
    /// <response code="409">The entry has already been reversed.</response>
    [HttpPost("ledger/{entryId:guid}/reverse")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(LedgerEntryResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Reverse(Guid customerId, Guid entryId, ReverseEntryRequest request,
        CancellationToken cancellationToken)
    {
        var reversal = await ledger.ReverseEntryAsync(customerId, entryId, request, cancellationToken);
        return CreatedAtAction(nameof(GetLedger), new { customerId }, reversal);
    }
}
