using Furniture.Application.DTOs.Reports;

namespace Furniture.Application.Interfaces;

/// <summary>
/// Read-only reports. Every number is calculated from the same records the khata uses, so reports
/// always agree with the ledger. CSV exports are Admin-only and are written to the audit log.
/// </summary>
public interface IReportService
{
    Task<OutstandingReportResponse> GetOutstandingAsync(OutstandingReportQuery query, CancellationToken cancellationToken);
    Task<SalesReportResponse> GetSalesAsync(SalesReportQuery query, CancellationToken cancellationToken);
    Task<ReceiptsReportResponse> GetReceiptsAsync(ReceiptsReportQuery query, CancellationToken cancellationToken);

    Task<CsvFile> ExportOutstandingAsync(OutstandingReportQuery query, CancellationToken cancellationToken);
    Task<CsvFile> ExportSalesAsync(SalesReportQuery query, CancellationToken cancellationToken);
    Task<CsvFile> ExportReceiptsAsync(ReceiptsReportQuery query, CancellationToken cancellationToken);
}
