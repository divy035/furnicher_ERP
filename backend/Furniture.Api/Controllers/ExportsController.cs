using Furniture.Api.Extensions;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Exports;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Reports;
using Furniture.Application.DTOs.Sales;
using Furniture.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Furniture.Api.Controllers;

/// <summary>
/// Excel (.xlsx) and PDF downloads, always in English, with the business letterhead.
/// <list type="bullet">
/// <item>One invoice / receipt / quotation: Staff and Admin (they can already open and print it).</item>
/// <item>Whole lists and reports (same filters as the screen): Admin only, at most 20,000 rows, written to the audit log.</item>
/// </list>
/// The ending chooses the format: <c>…/export.xlsx</c> or <c>…/export.pdf</c> (reports: <c>outstanding.xlsx</c> / <c>.pdf</c>).
/// All downloads are rate limited like the CSV downloads.
/// </summary>
[ApiController]
[Authorize(Policy = Policies.StaffOrAdmin)]
[EnableRateLimiting(RateLimitSettings.SensitivePolicy)]
[Produces(ExportFormats.XlsxContentType, ExportFormats.PdfContentType, "application/problem+json")]
[ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status401Unauthorized)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
public sealed class ExportsController(IExportService exports) : ControllerBase
{
    // ---------------------------------------------------------------- one document

    /// <summary>One invoice as Excel or PDF.</summary>
    /// <response code="404">Invoice not found.</response>
    [HttpGet("/api/v1/sales/{id:guid}/export.{format:regex(^(xlsx|pdf)$)}")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Invoice(Guid id, string format, CancellationToken cancellationToken) =>
        Download(await exports.InvoiceAsync(id, ExportFormats.Parse(format), cancellationToken));

    /// <summary>One receipt as Excel or PDF.</summary>
    /// <response code="404">Receipt not found.</response>
    [HttpGet("/api/v1/payments/{id:guid}/export.{format:regex(^(xlsx|pdf)$)}")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Receipt(Guid id, string format, CancellationToken cancellationToken) =>
        Download(await exports.ReceiptAsync(id, ExportFormats.Parse(format), cancellationToken));

    /// <summary>One quotation as Excel or PDF (always in English, like the printed quotation).</summary>
    /// <response code="404">Quotation not found.</response>
    [HttpGet("/api/v1/quotations/{id:guid}/export.{format:regex(^(xlsx|pdf)$)}")]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Quotation(Guid id, string format, CancellationToken cancellationToken) =>
        Download(await exports.QuotationAsync(id, ExportFormats.Parse(format), cancellationToken));

    // ---------------------------------------------------------------- whole lists (Admin)

    /// <summary>Every invoice that matches the list filters (search, status, dates, customer, sort), Admin only.</summary>
    /// <response code="400">Invalid filters, or more than 20,000 invoices.</response>
    [HttpGet("/api/v1/sales/export.{format:regex(^(xlsx|pdf)$)}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Invoices(string format, [FromQuery] SaleListQuery query, CancellationToken cancellationToken) =>
        Download(await exports.InvoiceListAsync(query, ExportFormats.Parse(format), cancellationToken));

    /// <summary>Every receipt that matches the list filters (search, status, mode, dates, customer, sort), Admin only.</summary>
    /// <response code="400">Invalid filters, or more than 20,000 receipts.</response>
    [HttpGet("/api/v1/payments/export.{format:regex(^(xlsx|pdf)$)}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Receipts(string format, [FromQuery] PaymentListQuery query, CancellationToken cancellationToken) =>
        Download(await exports.ReceiptListAsync(query, ExportFormats.Parse(format), cancellationToken));

    /// <summary>Every quotation that matches the list filters (search, dates, sort), Admin only.</summary>
    /// <response code="400">Invalid filters, or more than 20,000 quotations.</response>
    [HttpGet("/api/v1/quotations/export.{format:regex(^(xlsx|pdf)$)}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Quotations(string format, [FromQuery] QuotationListQuery query, CancellationToken cancellationToken) =>
        Download(await exports.QuotationListAsync(query, ExportFormats.Parse(format), cancellationToken));

    // ---------------------------------------------------------------- reports (Admin)

    /// <summary>The outstanding report (summary + every matching customer), Admin only.</summary>
    [HttpGet("/api/v1/reports/outstanding.{format:regex(^(xlsx|pdf)$)}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Outstanding(string format, [FromQuery] OutstandingReportQuery query, CancellationToken cancellationToken) =>
        Download(await exports.OutstandingReportAsync(query, ExportFormats.Parse(format), cancellationToken));

    /// <summary>The sales report as shown on screen (per day or month, with totals), Admin only.</summary>
    [HttpGet("/api/v1/reports/sales.{format:regex(^(xlsx|pdf)$)}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> SalesReport(string format, [FromQuery] SalesReportQuery query, CancellationToken cancellationToken) =>
        Download(await exports.SalesReportAsync(query, ExportFormats.Parse(format), cancellationToken));

    /// <summary>The receipts report as shown on screen (per day or month, by payment mode, with totals), Admin only.</summary>
    [HttpGet("/api/v1/reports/receipts.{format:regex(^(xlsx|pdf)$)}")]
    [Authorize(Policy = Policies.AdminOnly)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ReceiptsReport(string format, [FromQuery] ReceiptsReportQuery query, CancellationToken cancellationToken) =>
        Download(await exports.ReceiptsReportAsync(query, ExportFormats.Parse(format), cancellationToken));

    private FileContentResult Download(ExportFile file)
    {
        Response.Headers.CacheControl = "no-store";
        return File(file.Content, file.ContentType, file.FileName);
    }
}
