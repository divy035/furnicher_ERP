using Furniture.Application.DTOs.Exports;
using Furniture.Application.DTOs.Payments;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Reports;
using Furniture.Application.DTOs.Sales;

namespace Furniture.Application.Interfaces;

/// <summary>
/// Excel (.xlsx) and PDF downloads. Files are always in English (like the printed quotation and the CSVs).
/// One document (invoice, receipt, quotation): anyone who may open it. Whole lists and reports: Admin only,
/// at most <c>ReportRules.MaxExportRows</c> rows, written to the audit log.
/// </summary>
public interface IExportService
{
    Task<ExportFile> InvoiceAsync(Guid saleId, ExportFormat format, CancellationToken cancellationToken);
    Task<ExportFile> ReceiptAsync(Guid paymentId, ExportFormat format, CancellationToken cancellationToken);
    Task<ExportFile> QuotationAsync(Guid quotationId, ExportFormat format, CancellationToken cancellationToken);

    Task<ExportFile> InvoiceListAsync(SaleListQuery query, ExportFormat format, CancellationToken cancellationToken);
    Task<ExportFile> ReceiptListAsync(PaymentListQuery query, ExportFormat format, CancellationToken cancellationToken);
    Task<ExportFile> QuotationListAsync(QuotationListQuery query, ExportFormat format, CancellationToken cancellationToken);

    Task<ExportFile> OutstandingReportAsync(OutstandingReportQuery query, ExportFormat format, CancellationToken cancellationToken);
    Task<ExportFile> SalesReportAsync(SalesReportQuery query, ExportFormat format, CancellationToken cancellationToken);
    Task<ExportFile> ReceiptsReportAsync(ReceiptsReportQuery query, ExportFormat format, CancellationToken cancellationToken);
}
