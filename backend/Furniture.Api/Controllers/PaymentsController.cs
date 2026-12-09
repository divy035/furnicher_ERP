using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// Money received from customers.
/// Staff and Admin: list, view, record a payment. Admin only: reverse a payment.
/// Recording a payment adds a credit to the customer's khata in the same transaction.
/// Payments are reversed, never deleted; there is no PUT or DELETE.
/// </summary>
[ApiController]
[Route("api/v1/payments")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class PaymentsController(IPaymentService payments) : ControllerBase
{
    /// <summary>List payments (newest first) with search, filters and paging.</summary>
    /// <remarks>
    /// Examples: <c>?search=RCPT-000012</c>, <c>?customerId=…</c>, <c>?mode=Upi</c>, <c>?status=Reversed</c>,
    /// <c>?from=2026-04-01&amp;to=2026-04-30</c>. Default: all statuses, 20 per page (max 100).
    /// </remarks>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<PaymentListItem>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<PagedResult<PaymentListItem>> List([FromQuery] PaymentListQuery query, CancellationToken cancellationToken) =>
        payments.ListAsync(query, cancellationToken);

    /// <summary>Get one payment, with the customer's balance right now.</summary>
    /// <response code="404">Payment not found.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(PaymentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<PaymentResponse> Get(Guid id, CancellationToken cancellationToken) =>
        payments.GetAsync(id, cancellationToken);

    /// <summary>
    /// Record a payment (a part payment is fine). It reduces what the customer owes. The payment and the
    /// khata credit are saved together.
    /// </summary>
    /// <remarks>
    /// Send a new <c>clientRequestId</c> (a GUID) with each payment. If the same request is sent again,
    /// you get <b>200</b> with the original payment instead of a second one.
    /// If "Allow advance payments" is off in Settings, a payment larger than the amount due is rejected.
    /// </remarks>
    /// <response code="201">Payment recorded.</response>
    /// <response code="200">This clientRequestId was already used: the original payment is returned.</response>
    /// <response code="400">Invalid input, inactive customer, or advance payments are switched off. Nothing is saved.</response>
    /// <response code="409">The clientRequestId was already used for a different payment.</response>
    [HttpPost]
    [ProducesResponseType(typeof(PaymentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(PaymentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(CreatePaymentRequest request, CancellationToken cancellationToken)
    {
        var result = await payments.CreateAsync(request, cancellationToken);
        return result.AlreadyExisted
            ? Ok(result.Payment)
            : CreatedAtAction(nameof(Get), new { id = result.Payment.Id }, result.Payment);
    }

    /// <summary>
    /// Reverse a payment (Admin only), for example a bounced cheque or a wrong entry. Adds an equal,
    /// opposite khata debit. The reason is mandatory. Nothing is deleted.
    /// </summary>
    /// <response code="400">No reason, date before the payment, or the customer is inactive.</response>
    /// <response code="404">Payment not found.</response>
    /// <response code="409">The payment is already reversed.</response>
    [HttpPost("{id:guid}/reverse")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(PaymentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<PaymentResponse> Reverse(Guid id, ReversePaymentRequest request, CancellationToken cancellationToken) =>
        payments.ReverseAsync(id, request, cancellationToken);
}
