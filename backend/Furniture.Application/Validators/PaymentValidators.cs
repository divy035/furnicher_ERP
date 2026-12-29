using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Payments;
using Furniture.Domain.Enums;

namespace Furniture.Application.Validators;

public static class PaymentRules
{
    public const int ReferenceMaxLength = 100;
    public const int NotesMaxLength = 1000;
}

public sealed class CreatePaymentRequestValidator : AbstractValidator<CreatePaymentRequest>
{
    public CreatePaymentRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("Choose a customer.");

        RuleFor(x => x.Amount).Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Amount must be greater than ₹0.")
            .LessThanOrEqualTo(LedgerRules.MaxAmount).WithMessage($"Amount cannot be more than ₹{LedgerRules.MaxAmount:N2}.")
            .Must(a => ItemRules.HasAtMostDecimals(a, 2)).WithMessage("Amount can have at most 2 decimal places (paise).");

        RuleFor(x => x.Mode).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("mode is required: Cash, BankTransfer, Upi, Cheque, Card or Other.")
            .IsInEnum().WithMessage("mode must be Cash, BankTransfer, Upi, Cheque, Card or Other.");

        RuleFor(x => x.PaymentDate).ValidOptionalDate(clock);

        RuleFor(x => x.ReferenceNumber)
            .Must(r => (TextInput.CleanLine(r)?.Length ?? 0) <= PaymentRules.ReferenceMaxLength)
                .WithMessage($"Reference must be at most {PaymentRules.ReferenceMaxLength} characters.")
            .Must(r => !TextInput.HasControlCharacters(r)).WithMessage("Reference contains invalid characters.");

        RuleFor(x => x.ReferenceNumber)
            .Must(r => !string.IsNullOrWhiteSpace(r)).WithMessage("Enter the cheque number as the reference.")
            .When(x => x.Mode == PaymentMode.Cheque);

        RuleFor(x => x.Notes)
            .Must(n => (TextInput.CleanMultiline(n)?.Length ?? 0) <= PaymentRules.NotesMaxLength)
                .WithMessage($"Notes must be at most {PaymentRules.NotesMaxLength} characters.")
            .Must(n => !TextInput.HasControlCharacters(n, allowLineBreaks: true)).WithMessage("Notes contain invalid characters.");

        RuleFor(x => x.ClientRequestId ?? Guid.NewGuid())
            .NotEmpty().WithMessage("clientRequestId must be a GUID, or left out.")
            .OverridePropertyName("clientRequestId")
            .When(x => x.ClientRequestId is not null);
    }
}

public sealed class ReversePaymentRequestValidator : AbstractValidator<ReversePaymentRequest>
{
    public ReversePaymentRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Reason).MeaningfulReason();

        RuleFor(x => x.ReversalDate)
            .Must(d => d!.Value <= BusinessDate.Today(clock)).WithMessage("Reversal date cannot be in the future.")
            .When(x => x.ReversalDate is not null);
    }
}

public sealed class PaymentListQueryValidator : AbstractValidator<PaymentListQuery>
{
    public PaymentListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(CustomerRules.SearchMaxLength);
        RuleFor(x => x.SearchIn).IsInEnum();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.Mode).IsInEnum().When(x => x.Mode is not null);
        RuleFor(x => x.SortBy).IsInEnum();
        RuleFor(x => x.SortDirection).IsInEnum();
        RuleFor(x => x.To)
            .Must((q, to) => q.From is null || to is null || q.From <= to)
            .WithMessage("'to' must be on or after 'from'.");
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, CustomerRules.MaxPageSize);
    }
}
