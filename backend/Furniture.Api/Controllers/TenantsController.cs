using Furniture.Application.Common;
using Furniture.Application.DTOs.Tenants;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// Businesses (tenants) — CRUD for the <b>Super Admin only</b>. Log in first with
/// <c>POST /api/v1/auth/login</c> WITHOUT a tenantCode (Super Admin), put the accessToken in "Authorize",
/// then use these. A business's Admin then logs in with <c>tenantCode</c> + <c>adminUserName</c> + <c>adminPassword</c>.
/// A Super Admin can NOT see any business's customers, khata, invoices or reports.
/// DELETE is a soft delete: nothing is removed from the database and the business can be restored.
/// </summary>
[ApiController]
[Route("api/v1/tenants")]
[Authorize(Policy = Policies.SuperAdminOnly)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class TenantsController(ITenantAdminService tenants) : ControllerBase
{
    /// <summary>All businesses with their main Admin and number of users. Add <c>?includeDeleted=true</c> to also see deleted ones.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TenantResponse>), StatusCodes.Status200OK)]
    public Task<IReadOnlyList<TenantResponse>> List([FromQuery] bool includeDeleted, CancellationToken cancellationToken) =>
        tenants.ListAsync(includeDeleted, cancellationToken);

    /// <summary>One business (also a deleted one: see deletedAtUtc).</summary>
    /// <response code="404">Business not found.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<TenantResponse> Get(Guid id, CancellationToken cancellationToken) => tenants.GetAsync(id, cancellationToken);

    /// <summary>
    /// Create a business with its business code, name and first Admin (user name, full name, password).
    /// The Admin then logs in with: tenantCode = code, userName = adminUserName, password = adminPassword.
    /// </summary>
    /// <response code="201">Business created.</response>
    /// <response code="400">Invalid input, weak password, or the code is already used. Nothing is saved.</response>
    [HttpPost]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create(CreateTenantRequest request, CancellationToken cancellationToken)
    {
        var created = await tenants.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>
    /// Change the business code, name, active/inactive, and the main Admin's user name, full name and password
    /// (leave an admin field null to keep it). Deactivating signs out all its users at once; a new Admin
    /// password signs that Admin out everywhere.
    /// </summary>
    /// <response code="400">Invalid input, weak password, the code / user name is already used, or the business is deleted (restore it first). Nothing is saved.</response>
    /// <response code="404">Business not found.</response>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<TenantResponse> Update(Guid id, UpdateTenantRequest request, CancellationToken cancellationToken) =>
        tenants.UpdateAsync(id, request, cancellationToken);

    /// <summary>
    /// Delete a business (SOFT delete): it is switched off and hidden from the list and all its users are signed
    /// out, but NO data is removed. Undo with POST /api/v1/tenants/{id}/restore.
    /// </summary>
    /// <response code="204">Deleted (or it was already deleted).</response>
    /// <response code="404">Business not found.</response>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await tenants.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Upload (or replace) the business's logo. Choose a PNG, JPG, WEBP or SVG file of at most 512 KB.
    /// After the business's users log in, the logo is shown next to the business name and on quotations.
    /// </summary>
    /// <response code="200">Logo saved (hasLogo = true).</response>
    /// <response code="400">Not an allowed image, too big, or an SVG with scripts/outside links. Nothing is saved.</response>
    /// <response code="404">Business not found.</response>
    [HttpPut("{id:guid}/logo")]
    // No [Consumes] here on purpose: it would answer 415 before the login/role check runs.
    // Swagger still shows a file picker because the parameter is an IFormFile.
    [RequestSizeLimit(LogoRules.MaxBytes + 64 * 1024)]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<TenantResponse> UploadLogo(Guid id, IFormFile file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length is 0 or > LogoRules.MaxBytes)
        {
            throw new RequestValidationException("file", LogoRules.Hint);
        }
        using var memory = new MemoryStream((int)file.Length);
        await file.CopyToAsync(memory, cancellationToken);
        return await tenants.SetLogoAsync(id, memory.ToArray(), cancellationToken);
    }

    /// <summary>The business's logo image.</summary>
    /// <response code="404">Business not found, or it has no logo.</response>
    [HttpGet("{id:guid}/logo")]
    [Produces("image/png", "image/jpeg", "image/webp", "image/svg+xml", "application/problem+json")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetLogo(Guid id, CancellationToken cancellationToken)
    {
        var logo = await tenants.GetLogoAsync(id, cancellationToken) ?? throw new NotFoundException("This business has no logo.");
        return LogoResults.File(this, logo);
    }

    /// <summary>Remove the business's logo (the business name is then shown alone).</summary>
    /// <response code="404">Business not found.</response>
    [HttpDelete("{id:guid}/logo")]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<TenantResponse> RemoveLogo(Guid id, CancellationToken cancellationToken) => tenants.RemoveLogoAsync(id, cancellationToken);

    /// <summary>Restore a deleted business: it is visible and active again, and its users can log in.</summary>
    /// <response code="404">Business not found.</response>
    [HttpPost("{id:guid}/restore")]
    [ProducesResponseType(typeof(TenantResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public Task<TenantResponse> Restore(Guid id, CancellationToken cancellationToken) => tenants.RestoreAsync(id, cancellationToken);
}
