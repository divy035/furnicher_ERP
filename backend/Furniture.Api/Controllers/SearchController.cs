using Furniture.Application.Common;
using Furniture.Application.DTOs.Search;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Controllers;

/// <summary>
/// The search box in the app header (Staff and Admin). One text is searched in customers (name, code, phone),
/// items (name, code, category), invoices and receipts (number, reference, customer name/code/phone) and
/// quotations (number, party name, address) — only in the logged-in business. At most 5 hits of each kind.
/// </summary>
[ApiController]
[Route("api/v1/search")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class SearchController(ISearchService search) : ControllerBase
{
    /// <summary>Search everything, e.g. <c>GET /api/v1/search?q=sharma</c>.</summary>
    /// <response code="400">Less than 2 or more than 100 characters, or invalid characters.</response>
    [HttpGet]
    [ProducesResponseType(typeof(SearchResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<SearchResponse> Search([FromQuery] SearchQuery query, CancellationToken cancellationToken) =>
        search.SearchAsync(query, cancellationToken);
}
