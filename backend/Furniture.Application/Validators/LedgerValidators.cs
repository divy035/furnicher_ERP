using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Ledger;

namespace Furniture.Application.Validators;

public static class LedgerRules
{
    public const int ReasonMinLength = 5;
    public const int ReasonMaxLength = 400;
    public const int MaxPageSize = 500;
    /// <summary>Same limit as opening balances — guards against typing an extra zero.</summary>
    public const decimal MaxAmount = 999_999_999.99m;
    public static readonly DateOnly EarliestDate = new(2000, 1, 1);

    /// <summary>A reason that a person reading the khata later can understand.</summary>
    internal static IRuleBuilderOptions<T, string> MeaningfulReason<T>(this IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(r => !string.IsNullOrWhiteSpace(r)).WithMessage("A reason is required.")
            .Must(r => !TextInput.HasControlCharacters(r)).WithMessage("Reason contains invalid characters.")
            .Must(r => TextInput.CleanLine(r)!.Length is >= ReasonMinLength and <= ReasonMaxLength)
                .WithMessage($"Reason must be {ReasonMinLength}-{ReasonMaxLength} characters, explaining why.");
}

public sealed class LedgerQueryValidator : AbstractValidator<LedgerQuery>
{
    public LedgerQueryValidator()
    {
        RuleFor(x => x.To)
            .Must((q, to) => q.From is null || to is null || q.From <= to)
            .WithMessage("'to' must be on or after 'from'.");
        RuleForEach(x => x.Types).IsInEnum();
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, LedgerRules.MaxPageSize);
    }
}

public sealed class AdjustmentRequestValidator : AbstractValidator<AdjustmentRequest>
{
    public AdjustmentRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Direction).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("direction is required: 'IncreaseDue' (customer owes more) or 'DecreaseDue' (customer owes less).")
            .IsInEnum().WithMessage("direction must be 'IncreaseDue' or 'DecreaseDue'.");

        RuleFor(x => x.Amount).Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Amount must be greater than ₹0.")
            .LessThanOrEqualTo(LedgerRules.MaxAmount).WithMessage($"Amount cannot be more than ₹{LedgerRules.MaxAmount:N2}.")
            .Must(a => decimal.Round(a, 2) == a).WithMessage("Amount can have at most 2 decimal places (paise).");

        RuleFor(x => x.EntryDate).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("entryDate is required.")
            .Must(d => d!.Value >= LedgerRules.EarliestDate).WithMessage($"Date must be on or after {LedgerRules.EarliestDate:yyyy-MM-dd}.")
            .Must(d => d!.Value <= BusinessDate.Today(clock)).WithMessage("Date cannot be in the future.");

        RuleFor(x => x.Reason).MeaningfulReason();
    }
}

public sealed class ReverseEntryRequestValidator : AbstractValidator<ReverseEntryRequest>
{
    public ReverseEntryRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Reason).MeaningfulReason();

        RuleFor(x => x.ReversalDate)
            .Must(d => d!.Value <= BusinessDate.Today(clock)).WithMessage("Reversal date cannot be in the future.")
            .When(x => x.ReversalDate is not null);
    }
}
