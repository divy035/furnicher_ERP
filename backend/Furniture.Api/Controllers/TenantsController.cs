using Furniture.Application.Common;
using Furniture.Application.DTOs.Tenants;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// Businesses (tenants) — Super Admin only. A Super Admin can create a business with its first
/// Admin, rename it, change its login code, or deactivate it. A Super Admin can NOT see any
/// business's customers, khata, invoices or reports. There is no DELETE.
/// </summary>
[ApiController]
[Route("api/v1/tenants")]
[Authorize(Policy = Policies.SuperAdminOnly)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class TenantsController(ITenantAdminService tenants) : ControllerBase
{
    /// <summary>All businesses with their number of users.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TenantResponse>), StatusCodes.Status200OK)]
    public Task<IReadOnlyList<TenantResponse>> List(CancellationToken cancellationToken) => tenants.ListAsync(cancellationToken);

    /// <summary>One business.</summary>
    /// <response code="404">Business not found.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<TenantResponse> Get(Guid id, CancellationToken cancellationToken) => tenants.GetAsync(id, cancellationToken);

    /// <summary>Create a business and its first Admin. The Admin then logs in with the business code.</summary>
    /// <response code="201">Business created.</response>
    /// <response code="400">Invalid input or the code is already used. Nothing is saved.</response>
    [HttpPost]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create(CreateTenantRequest request, CancellationToken cancellationToken)
    {
        var created = await tenants.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>Rename, change the login code, or activate/deactivate. Deactivating signs out all its users at once.</summary>
    /// <response code="400">Invalid input or the code is already used.</response>
    /// <response code="404">Business not found.</response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<TenantResponse> Update(Guid id, UpdateTenantRequest request, CancellationToken cancellationToken) =>
        tenants.UpdateAsync(id, request, cancellationToken);
}
