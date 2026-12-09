using Furniture.Api.Extensions;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Reports;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Furniture.Api.Controllers;

/// <summary>
/// Read-only reports. Staff and Admin can view them. CSV downloads are Admin only and are written to the audit log.
/// Every figure agrees with the customer ledger (khata).
/// </summary>
[ApiController]
[Route("api/v1/reports")]
[Authorize(Policy = Policies.StaffOrAdmin)]
[Produces("application/json")]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class ReportsController(IReportService reports) : ControllerBase
{
    private const string CsvContentType = "text/csv; charset=utf-8";

    /// <summary>Who owes money (or has paid in advance), biggest balance first, with totals for all matching customers.</summary>
    /// <remarks>
    /// Examples: <c>?type=Advance</c>, <c>?minAmount=5000</c>, <c>?search=ramesh&amp;sortBy=Name&amp;sortDirection=Asc</c>.
    /// The summary covers every customer that matches the filters, not just the current page.
    /// </remarks>
    [HttpGet("outstanding")]
    [ProducesResponseType(typeof(OutstandingReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<OutstandingReportResponse> Outstanding([FromQuery] OutstandingReportQuery query, CancellationToken cancellationToken) =>
        reports.GetOutstandingAsync(query, cancellationToken);

    /// <summary>Date-wise sales: invoices and totals per day or month. Only active invoices are counted; cancelled ones are shown separately.</summary>
    /// <remarks>Dates are invoice dates (yyyy-MM-dd). Default range: the 1st of this month until today. Days without sales are not listed.</remarks>
    [HttpGet("sales")]
    [ProducesResponseType(typeof(SalesReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<SalesReportResponse> Sales([FromQuery] SalesReportQuery query, CancellationToken cancellationToken) =>
        reports.GetSalesAsync(query, cancellationToken);

    /// <summary>Date-wise receipts: payments and totals per day or month, with a split by payment mode. Reversed payments are shown separately.</summary>
    /// <remarks>Dates are payment dates (yyyy-MM-dd). Default range: the 1st of this month until today.</remarks>
    [HttpGet("receipts")]
    [ProducesResponseType(typeof(ReceiptsReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public Task<ReceiptsReportResponse> Receipts([FromQuery] ReceiptsReportQuery query, CancellationToken cancellationToken) =>
        reports.GetReceiptsAsync(query, cancellationToken);

    /// <summary>Download the outstanding report as CSV (Admin only). All matching customers, no paging.</summary>
    /// <response code="400">Too many rows (limit 20,000) or invalid filters.</response>
    [HttpGet("outstanding.csv")]
    [Authorize(Policy = Policies.AdminOnly)]
    [EnableRateLimiting(RateLimitSettings.SensitivePolicy)]
    [Produces(CsvContentType)]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> OutstandingCsv([FromQuery] OutstandingReportQuery query, CancellationToken cancellationToken)
    {
        var file = await reports.ExportOutstandingAsync(query, cancellationToken);
        return File(file.Content, CsvContentType, file.FileName);
    }

    /// <summary>Download every invoice in the date range as CSV (Admin only), including cancelled ones with their status.</summary>
    /// <response code="400">Too many rows (limit 20,000) or invalid dates.</response>
    [HttpGet("sales.csv")]
    [Authorize(Policy = Policies.AdminOnly)]
    [EnableRateLimiting(RateLimitSettings.SensitivePolicy)]
    [Produces(CsvContentType)]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SalesCsv([FromQuery] SalesReportQuery query, CancellationToken cancellationToken)
    {
        var file = await reports.ExportSalesAsync(query, cancellationToken);
        return File(file.Content, CsvContentType, file.FileName);
    }

    /// <summary>Download every payment in the date range as CSV (Admin only), including reversed ones with their status.</summary>
    /// <response code="400">Too many rows (limit 20,000) or invalid dates.</response>
    [HttpGet("receipts.csv")]
    [Authorize(Policy = Policies.AdminOnly)]
    [EnableRateLimiting(RateLimitSettings.SensitivePolicy)]
    [Produces(CsvContentType)]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ReceiptsCsv([FromQuery] ReceiptsReportQuery query, CancellationToken cancellationToken)
    {
        var file = await reports.ExportReceiptsAsync(query, cancellationToken);
        return File(file.Content, CsvContentType, file.FileName);
    }
}
