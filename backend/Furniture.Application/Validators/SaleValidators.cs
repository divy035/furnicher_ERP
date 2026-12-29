using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Sales;

namespace Furniture.Application.Validators;

public static class SaleRules
{
    public const int MaxLines = 50;
    public const int NotesMaxLength = 1000;
}

public sealed class SaleLineRequestValidator : AbstractValidator<SaleLineRequest>
{
    public SaleLineRequestValidator()
    {
        RuleFor(x => x.ItemId).NotEmpty().WithMessage("Choose an item for this line.");

        RuleFor(x => x.Quantity).ValidQuantity();

        RuleFor(x => x.UnitPrice ?? 1m).Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Price must be greater than ₹0.")
            .LessThanOrEqualTo(ItemRules.MaxPrice).WithMessage($"Price cannot be more than ₹{ItemRules.MaxPrice:N2}.")
            .Must(p => ItemRules.HasAtMostDecimals(p, 2)).WithMessage("Price can have at most 2 decimal places (paise).")
            .OverridePropertyName("unitPrice")
            .When(x => x.UnitPrice is not null);

        RuleFor(x => x.DiscountAmount).Cascade(CascadeMode.Stop)
            .GreaterThanOrEqualTo(0).WithMessage("Discount cannot be negative.")
            .LessThanOrEqualTo(ItemRules.MaxPrice).WithMessage($"Discount cannot be more than ₹{ItemRules.MaxPrice:N2}.")
            .Must(d => ItemRules.HasAtMostDecimals(d, 2)).WithMessage("Discount can have at most 2 decimal places (paise).");
    }
}

public sealed class CreateSaleRequestValidator : AbstractValidator<CreateSaleRequest>
{
    public CreateSaleRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("Choose a customer.");

        RuleFor(x => x.InvoiceDate).ValidOptionalDate(clock);

        RuleFor(x => x.Lines).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Add at least one item line.")
            .Must(l => l.Count > 0).WithMessage("Add at least one item line.")
            .Must(l => l.Count <= SaleRules.MaxLines).WithMessage($"An invoice can have at most {SaleRules.MaxLines} lines.");

        RuleForEach(x => x.Lines)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("A line cannot be empty.")
            .SetValidator(new SaleLineRequestValidator());

        RuleFor(x => x.Notes)
            .Must(n => (TextInput.CleanMultiline(n)?.Length ?? 0) <= SaleRules.NotesMaxLength)
                .WithMessage($"Notes must be at most {SaleRules.NotesMaxLength} characters.")
            .Must(n => !TextInput.HasControlCharacters(n, allowLineBreaks: true)).WithMessage("Notes contain invalid characters.");

        RuleFor(x => x.ClientRequestId ?? Guid.NewGuid())
            .NotEmpty().WithMessage("clientRequestId must be a GUID, or left out.")
            .OverridePropertyName("clientRequestId")
            .When(x => x.ClientRequestId is not null);
    }
}

public sealed class CancelSaleRequestValidator : AbstractValidator<CancelSaleRequest>
{
    public CancelSaleRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Reason).MeaningfulReason();

        RuleFor(x => x.CancellationDate)
            .Must(d => d!.Value <= BusinessDate.Today(clock)).WithMessage("Cancellation date cannot be in the future.")
            .When(x => x.CancellationDate is not null);
    }
}

public sealed class SaleListQueryValidator : AbstractValidator<SaleListQuery>
{
    public SaleListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(CustomerRules.SearchMaxLength);
        RuleFor(x => x.SearchIn).IsInEnum();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.SortBy).IsInEnum();
        RuleFor(x => x.SortDirection).IsInEnum();
        RuleFor(x => x.To)
            .Must((q, to) => q.From is null || to is null || q.From <= to)
            .WithMessage("'to' must be on or after 'from'.");
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, CustomerRules.MaxPageSize);
    }
}
