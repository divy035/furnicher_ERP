using System.Globalization;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Common;
using Furniture.Application.DTOs.Customers;
using Furniture.Application.DTOs.Reports;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Domain.Entities;
using Furniture.Domain.Enums;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Services;

/// <summary>
/// Read-only reports. Nothing here changes data.
///
/// Every figure comes from the same records the khata uses, so reports always agree with the ledger:
///   - a customer's balance is Σ debit − Σ credit of their ledger entries (LedgerMath's rule);
///   - sales totals add up the Active invoices' GrandTotal, whose ledger debit always equals it;
///   - receipt totals add up the Active payments' Amount, whose ledger credit always equals it.
/// Tests check each of these against the ledger.
///
/// CSV exports (Admin only) use <see cref="CsvWriter"/> (formula-safe), are capped at
/// <see cref="ReportRules.MaxExportRows"/> rows, and are written to the audit log.
/// </summary>
public sealed class ReportService(AppDbContext db, IAuditLogger audit, TimeProvider clock) : IReportService
{
    private const string AuditEntity = "Report";

    // ---------------------------------------------------------------- outstanding customers

    public async Task<OutstandingReportResponse> GetOutstandingAsync(OutstandingReportQuery query,
        CancellationToken cancellationToken)
    {
        var rows = OutstandingRows(query);

        // Totals for ALL matching customers (not just this page). Done in memory from the balances:
        // SQL Server cannot add up a per-customer sub-total inside one query.
        var balances = await rows.Select(r => r.Balance).ToListAsync(cancellationToken);
        var totalDue = balances.Where(b => b > 0).Sum();
        var totalAdvance = -balances.Where(b => b < 0).Sum();
        var summary = new OutstandingSummary(balances.Count, totalDue, totalAdvance, totalDue - totalAdvance);

        var page = await Ordered(rows, query)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new OutstandingReportResponse(summary,
            new PagedResult<OutstandingRow>(page.Select(ToRow).ToList(), query.Page, query.PageSize, balances.Count));
    }

    public async Task<CsvFile> ExportOutstandingAsync(OutstandingReportQuery query, CancellationToken cancellationToken)
    {
        var rows = OutstandingRows(query);
        await EnsureExportSizeAsync(await rows.CountAsync(cancellationToken));

        var data = (await Ordered(rows, query).ToListAsync(cancellationToken)).Select(ToRow).ToList();

        var csv = new CsvWriter().Row("Customer code", "Name", "Phone", "Active", "Status", "Amount", "Balance (due +, advance -)",
            "Last sale date", "Last payment date");
        foreach (var r in data)
        {
            csv.Row(r.Code, r.Name, r.Phone, r.IsActive, r.Status.ToString(), r.Amount, r.Balance, r.LastSaleDate, r.LastPaymentDate);
        }

        await AuditExportAsync("outstanding-customers", data.Count,
            $"type {query.Type}" + (query.MinAmount is { } min ? $", min {Rupees.Format(min)}" : "") +
            (TextInput.CleanLine(query.Search) is { } s ? $", search '{s}'" : ""), cancellationToken);

        return new CsvFile($"outstanding-customers-{BusinessDate.Today(clock):yyyy-MM-dd}.csv", csv.ToBytes());
    }

    private IQueryable<OutstandingProjection> OutstandingRows(OutstandingReportQuery query)
    {
        var customers = db.Customers.AsNoTracking();

        var term = TextInput.CleanLine(query.Search);
        if (term is not null)
        {
            // Phones are stored as digits only, so "98765 43210" searches for "9876543210".
            var digits = new string(term.Where(char.IsAsciiDigit).ToArray());
            var phoneTerm = digits.Length >= 3 ? digits : null;

            // EF Core sends the term as a parameter and escapes LIKE wildcards: injection-safe.
            customers = customers.Where(c =>
                c.Name.Contains(term) || c.Code.Contains(term) || (phoneTerm != null && c.Phone.Contains(phoneTerm)));
        }

        var rows = customers.Select(c => new OutstandingProjection
        {
            Id = c.Id,
            Code = c.Code,
            Name = c.Name,
            Phone = c.Phone,
            IsActive = c.IsActive,
            // The one balance rule: Σ debit − Σ credit.
            Balance = c.LedgerEntries.Sum(e => e.Debit - e.Credit),
            LastSaleDate = c.Sales.Where(s => s.Status == SaleStatus.Active).Max(s => (DateOnly?)s.InvoiceDate),
            LastPaymentDate = c.Payments.Where(p => p.Status == PaymentStatus.Active).Max(p => (DateOnly?)p.PaymentDate)
        });

        rows = query.Type switch
        {
            OutstandingType.Due => rows.Where(r => r.Balance > 0),
            OutstandingType.Advance => rows.Where(r => r.Balance < 0),
            _ => rows
        };

        if (query.MinAmount is { } minAmount && minAmount > 0)
        {
            rows = rows.Where(r => r.Balance >= minAmount || r.Balance <= -minAmount);
        }
        return rows;
    }

    private static IQueryable<OutstandingProjection> Ordered(IQueryable<OutstandingProjection> rows, OutstandingReportQuery query)
    {
        var desc = query.SortDirection == SortDirection.Desc;
        // Code is the final tie-breaker so paging is stable.
        return query.SortBy switch
        {
            OutstandingSortBy.Name => desc ? rows.OrderByDescending(r => r.Name).ThenBy(r => r.Code) : rows.OrderBy(r => r.Name).ThenBy(r => r.Code),
            OutstandingSortBy.Code => desc ? rows.OrderByDescending(r => r.Code) : rows.OrderBy(r => r.Code),
            OutstandingSortBy.LastPayment => desc
                ? rows.OrderByDescending(r => r.LastPaymentDate).ThenBy(r => r.Code)
                : rows.OrderBy(r => r.LastPaymentDate).ThenBy(r => r.Code),
            _ => desc ? rows.OrderByDescending(r => r.Balance).ThenBy(r => r.Code) : rows.OrderBy(r => r.Balance).ThenBy(r => r.Code)
        };
    }

    private static OutstandingRow ToRow(OutstandingProjection r) => new(
        r.Id, r.Code, r.Name, r.Phone, r.IsActive, r.Balance, CustomerBalanceSummary.StatusOf(r.Balance),
        Math.Abs(r.Balance), r.LastSaleDate, r.LastPaymentDate);

    private sealed class OutstandingProjection
    {
        public Guid Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Phone { get; init; } = string.Empty;
        public bool IsActive { get; init; }
        public decimal Balance { get; init; }
        public DateOnly? LastSaleDate { get; init; }
        public DateOnly? LastPaymentDate { get; init; }
    }

    // ---------------------------------------------------------------- sales

    public async Task<SalesReportResponse> GetSalesAsync(SalesReportQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = ResolveRange(query.From, query.To);
        var invoices = SalesInRange(from, to, query.CustomerId);

        var days = await invoices.Where(s => s.Status == SaleStatus.Active)
            .GroupBy(s => s.InvoiceDate)
            .Select(g => new
            {
                Date = g.Key,
                Count = g.Count(),
                Sub = g.Sum(s => s.SubTotal),
                Discount = g.Sum(s => s.DiscountTotal),
                Total = g.Sum(s => s.GrandTotal)
            })
            .OrderBy(d => d.Date)
            .ToListAsync(cancellationToken);

        var cancelled = await invoices.Where(s => s.Status == SaleStatus.Cancelled)
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Total = g.Sum(s => s.GrandTotal) })
            .SingleOrDefaultAsync(cancellationToken);

        var rows = Group(days, query.GroupBy, d => d.Date)
            .Select(g => new SalesReportRow(g.Period, g.Label, g.Items.Sum(d => d.Count),
                g.Items.Sum(d => d.Sub), g.Items.Sum(d => d.Discount), g.Items.Sum(d => d.Total)))
            .ToList();

        var summary = new SalesReportSummary(
            rows.Sum(r => r.InvoiceCount), rows.Sum(r => r.SubTotal), rows.Sum(r => r.DiscountTotal), rows.Sum(r => r.GrandTotal),
            cancelled?.Count ?? 0, cancelled?.Total ?? 0m);

        return new SalesReportResponse(from, to, query.GroupBy, summary, rows);
    }

    public async Task<CsvFile> ExportSalesAsync(SalesReportQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = ResolveRange(query.From, query.To);
        var invoices = SalesInRange(from, to, query.CustomerId);
        await EnsureExportSizeAsync(await invoices.CountAsync(cancellationToken));

        var data = await invoices
            .OrderBy(s => s.InvoiceDate).ThenBy(s => s.InvoiceNumber)
            .Select(s => new
            {
                s.InvoiceNumber, s.InvoiceDate, CustomerCode = s.Customer.Code, CustomerName = s.Customer.Name,
                s.Status, Lines = s.Lines.Count, s.SubTotal, s.DiscountTotal, s.TaxTotal, s.GrandTotal, s.CancellationReason
            })
            .ToListAsync(cancellationToken);

        // Every invoice in the range is listed (cancelled ones too, with their status) so the owner can reconcile.
        var csv = new CsvWriter().Row("Invoice number", "Invoice date", "Customer code", "Customer name", "Status", "Lines",
            "Sub total", "Discount", "Tax", "Grand total", "Cancellation reason");
        foreach (var s in data)
        {
            csv.Row(s.InvoiceNumber, s.InvoiceDate, s.CustomerCode, s.CustomerName, s.Status.ToString(), s.Lines,
                s.SubTotal, s.DiscountTotal, s.TaxTotal, s.GrandTotal, s.CancellationReason);
        }

        await AuditExportAsync("sales", data.Count, $"{from:yyyy-MM-dd} to {to:yyyy-MM-dd}" +
            (query.CustomerId is { } c ? $", customer {c}" : ""), cancellationToken);

        return new CsvFile($"sales-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}.csv", csv.ToBytes());
    }

    private IQueryable<Sale> SalesInRange(DateOnly from, DateOnly to, Guid? customerId)
    {
        var invoices = db.Sales.AsNoTracking().Where(s => s.InvoiceDate >= from && s.InvoiceDate <= to);
        return customerId is { } id ? invoices.Where(s => s.CustomerId == id) : invoices;
    }

    // ---------------------------------------------------------------- receipts

    public async Task<ReceiptsReportResponse> GetReceiptsAsync(ReceiptsReportQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = ResolveRange(query.From, query.To);
        var payments = PaymentsInRange(from, to, query.CustomerId, query.Mode);

        var days = await payments.Where(p => p.Status == PaymentStatus.Active)
            .GroupBy(p => p.PaymentDate)
            .Select(g => new { Date = g.Key, Count = g.Count(), Total = g.Sum(p => p.Amount) })
            .OrderBy(d => d.Date)
            .ToListAsync(cancellationToken);

        var byMode = await payments.Where(p => p.Status == PaymentStatus.Active)
            .GroupBy(p => p.Mode)
            .Select(g => new { Mode = g.Key, Count = g.Count(), Total = g.Sum(p => p.Amount) })
            .ToListAsync(cancellationToken);

        var reversed = await payments.Where(p => p.Status == PaymentStatus.Reversed)
            .GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Total = g.Sum(p => p.Amount) })
            .SingleOrDefaultAsync(cancellationToken);

        var rows = Group(days, query.GroupBy, d => d.Date)
            .Select(g => new ReceiptsReportRow(g.Period, g.Label, g.Items.Sum(d => d.Count), g.Items.Sum(d => d.Total)))
            .ToList();

        var summary = new ReceiptsReportSummary(
            rows.Sum(r => r.PaymentCount), rows.Sum(r => r.Amount), reversed?.Count ?? 0, reversed?.Total ?? 0m,
            byMode.OrderByDescending(m => m.Total).ThenBy(m => m.Mode)
                .Select(m => new PaymentModeTotal(m.Mode, m.Count, m.Total)).ToList());

        return new ReceiptsReportResponse(from, to, query.GroupBy, summary, rows);
    }

    public async Task<CsvFile> ExportReceiptsAsync(ReceiptsReportQuery query, CancellationToken cancellationToken)
    {
        var (from, to) = ResolveRange(query.From, query.To);
        var payments = PaymentsInRange(from, to, query.CustomerId, query.Mode);
        await EnsureExportSizeAsync(await payments.CountAsync(cancellationToken));

        var data = await payments
            .OrderBy(p => p.PaymentDate).ThenBy(p => p.ReceiptNumber)
            .Select(p => new
            {
                p.ReceiptNumber, p.PaymentDate, CustomerCode = p.Customer.Code, CustomerName = p.Customer.Name,
                p.Mode, p.ReferenceNumber, p.Amount, p.Status, p.ReversalReason
            })
            .ToListAsync(cancellationToken);

        var csv = new CsvWriter().Row("Receipt number", "Payment date", "Customer code", "Customer name", "Mode", "Reference",
            "Amount", "Status", "Reversal reason");
        foreach (var p in data)
        {
            csv.Row(p.ReceiptNumber, p.PaymentDate, p.CustomerCode, p.CustomerName, p.Mode.ToString(), p.ReferenceNumber,
                p.Amount, p.Status.ToString(), p.ReversalReason);
        }

        await AuditExportAsync("receipts", data.Count, $"{from:yyyy-MM-dd} to {to:yyyy-MM-dd}" +
            (query.Mode is { } m ? $", mode {m}" : "") + (query.CustomerId is { } c ? $", customer {c}" : ""), cancellationToken);

        return new CsvFile($"receipts-{from:yyyy-MM-dd}-to-{to:yyyy-MM-dd}.csv", csv.ToBytes());
    }

    private IQueryable<Payment> PaymentsInRange(DateOnly from, DateOnly to, Guid? customerId, PaymentMode? mode)
    {
        var payments = db.Payments.AsNoTracking().Where(p => p.PaymentDate >= from && p.PaymentDate <= to);
        if (customerId is { } id)
        {
            payments = payments.Where(p => p.CustomerId == id);
        }
        return mode is { } m ? payments.Where(p => p.Mode == m) : payments;
    }

    // ---------------------------------------------------------------- helpers

    /// <summary>Default range: the 1st of this month until today (Indian time).</summary>
    private (DateOnly From, DateOnly To) ResolveRange(DateOnly? from, DateOnly? to)
    {
        var today = BusinessDate.Today(clock);
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (start > end)
        {
            throw new RequestValidationException("from", "'from' must be on or before 'to'.");
        }
        if (end.DayNumber - start.DayNumber > ReportRules.MaxRangeDays)
        {
            throw new RequestValidationException("to", $"The date range can be at most {ReportRules.MaxRangeDays} days.");
        }
        return (start, end);
    }

    private sealed record Bucket<T>(DateOnly Period, string Label, IReadOnlyList<T> Items);

    /// <summary>Groups per-day rows into days or months (the 1st of the month), oldest first.</summary>
    private static IEnumerable<Bucket<T>> Group<T>(IEnumerable<T> days, ReportGroupBy groupBy, Func<T, DateOnly> dateOf) =>
        groupBy == ReportGroupBy.Month
            ? days.GroupBy(d => new DateOnly(dateOf(d).Year, dateOf(d).Month, 1))
                .OrderBy(g => g.Key)
                .Select(g => new Bucket<T>(g.Key, g.Key.ToString("yyyy-MM", CultureInfo.InvariantCulture), g.ToList()))
            : days.GroupBy(dateOf)
                .OrderBy(g => g.Key)
                .Select(g => new Bucket<T>(g.Key, g.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), g.ToList()));

    private static Task EnsureExportSizeAsync(int rowCount) =>
        rowCount > ReportRules.MaxExportRows
            ? throw new BusinessRuleException(
                $"This export has {rowCount:N0} rows, and the limit is {ReportRules.MaxExportRows:N0}. Choose fewer dates or add a filter.")
            : Task.CompletedTask;

    private Task AuditExportAsync(string report, int rows, string filters, CancellationToken cancellationToken) =>
        audit.LogAsync("Report.Exported", AuditEntity, report, $"CSV '{report}': {rows} row(s). Filters: {filters}.",
            cancellationToken: cancellationToken);
}
