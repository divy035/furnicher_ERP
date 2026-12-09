using FluentValidation;
using Furniture.Application.DTOs.Reports;

namespace Furniture.Application.Validators;

public static class ReportRules
{
    /// <summary>About 10 years: far more than a small business needs, and it stops silly requests.</summary>
    public const int MaxRangeDays = 3660;
    /// <summary>A CSV download is capped so one request cannot pull the whole database.</summary>
    public const int MaxExportRows = 20_000;
}

/// <summary>Shared from/to rules for the sales and receipts reports.</summary>
public sealed class ReportRangeValidator : AbstractValidator<IReportRange>
{
    public ReportRangeValidator()
    {
        RuleFor(x => x.From)
            .Must(d => d!.Value >= LedgerRules.EarliestDate)
            .WithMessage($"'from' must be on or after {LedgerRules.EarliestDate:yyyy-MM-dd}.")
            .When(x => x.From is not null);

        RuleFor(x => x.To)
            .Must(d => d!.Value >= LedgerRules.EarliestDate)
            .WithMessage($"'to' must be on or after {LedgerRules.EarliestDate:yyyy-MM-dd}.")
            .When(x => x.To is not null);

        RuleFor(x => x.To)
            .Must((q, to) => q.From is null || to is null || q.From <= to)
            .WithMessage("'to' must be on or after 'from'.");

        RuleFor(x => x.To)
            .Must((q, to) => q.From is null || to is null || to.Value.DayNumber - q.From.Value.DayNumber <= ReportRules.MaxRangeDays)
            .WithMessage($"The date range can be at most {ReportRules.MaxRangeDays} days.");
    }
}

public sealed class SalesReportQueryValidator : AbstractValidator<SalesReportQuery>
{
    public SalesReportQueryValidator()
    {
        Include(new ReportRangeValidator());
        RuleFor(x => x.GroupBy).IsInEnum();
    }
}

public sealed class ReceiptsReportQueryValidator : AbstractValidator<ReceiptsReportQuery>
{
    public ReceiptsReportQueryValidator()
    {
        Include(new ReportRangeValidator());
        RuleFor(x => x.GroupBy).IsInEnum();
        RuleFor(x => x.Mode).IsInEnum().When(x => x.Mode is not null);
    }
}

public sealed class OutstandingReportQueryValidator : AbstractValidator<OutstandingReportQuery>
{
    public OutstandingReportQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(CustomerRules.SearchMaxLength);
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.SortBy).IsInEnum();
        RuleFor(x => x.SortDirection).IsInEnum();
        RuleFor(x => x.MinAmount ?? 0m).Cascade(CascadeMode.Stop)
            .GreaterThanOrEqualTo(0).WithMessage("minAmount cannot be negative.")
            .LessThanOrEqualTo(LedgerRules.MaxAmount).WithMessage($"minAmount cannot be more than ₹{LedgerRules.MaxAmount:N2}.")
            .OverridePropertyName("minAmount")
            .When(x => x.MinAmount is not null);
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, CustomerRules.MaxPageSize);
    }
}
