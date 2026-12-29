using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Items;

namespace Furniture.Application.Validators;

/// <summary>Name, category, description, unit and prices — shared by create and update.</summary>
public sealed class ItemProfileFieldsValidator : AbstractValidator<IItemProfileFields>
{
    public ItemProfileFieldsValidator()
    {
        RuleFor(x => x.Name).Cascade(CascadeMode.Stop)
            .Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Item name is required.")
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Name contains invalid characters.")
            .Must(n => TextInput.CleanLine(n)!.Length is >= ItemRules.NameMinLength and <= ItemRules.NameMaxLength)
                .WithMessage($"Name must be {ItemRules.NameMinLength}-{ItemRules.NameMaxLength} characters.");

        RuleFor(x => x.Description)
            .Must(d => (TextInput.CleanMultiline(d)?.Length ?? 0) <= ItemRules.DescriptionMaxLength)
                .WithMessage($"Description must be at most {ItemRules.DescriptionMaxLength} characters.")
            .Must(d => !TextInput.HasControlCharacters(d, allowLineBreaks: true)).WithMessage("Description contains invalid characters.");

        RuleFor(x => x.Unit).Cascade(CascadeMode.Stop)
            .Must(u => !string.IsNullOrWhiteSpace(u)).WithMessage("Unit is required, for example pcs, set or sq ft.")
            .Must(u => ItemRules.IsValidUnit(ItemRules.NormalizeUnit(u)))
                .WithMessage($"Unit must be up to {ItemRules.UnitMaxLength} characters: letters, numbers, spaces, '.' or '/' (for example pcs, set, sq ft).");

        RuleFor(x => x.SellingPrice).Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Selling price must be greater than ₹0.")
            .LessThanOrEqualTo(ItemRules.MaxPrice).WithMessage($"Selling price cannot be more than ₹{ItemRules.MaxPrice:N2}.")
            .Must(p => ItemRules.HasAtMostDecimals(p, 2)).WithMessage("Price can have at most 2 decimal places (paise).");

        RuleFor(x => x.CostPrice ?? 0m).Cascade(CascadeMode.Stop)
            .GreaterThanOrEqualTo(0).WithMessage("Cost price cannot be negative.")
            .LessThanOrEqualTo(ItemRules.MaxPrice).WithMessage($"Cost price cannot be more than ₹{ItemRules.MaxPrice:N2}.")
            .Must(p => ItemRules.HasAtMostDecimals(p, 2)).WithMessage("Price can have at most 2 decimal places (paise).")
            .OverridePropertyName("costPrice")
            .When(x => x.CostPrice is not null);
    }
}

public sealed class CreateItemRequestValidator : AbstractValidator<CreateItemRequest>
{
    public CreateItemRequestValidator()
    {
        Include(new ItemProfileFieldsValidator());

        RuleFor(x => x.Code).Cascade(CascadeMode.Stop)
            .Must(c => !string.IsNullOrWhiteSpace(c)).WithMessage("Item code (SKU) is required.")
            .Must(c => ItemRules.IsValidCode(ItemRules.NormalizeCode(c)))
                .WithMessage($"Code must be {ItemRules.CodeMinLength}-{ItemRules.CodeMaxLength} characters: letters, numbers, '-', '_', '.' or '/' (for example SOFA-3S).");

        RuleFor(x => x.OpeningStock).Cascade(CascadeMode.Stop)
            .GreaterThanOrEqualTo(0).WithMessage("Opening stock cannot be negative.")
            .LessThanOrEqualTo(ItemRules.MaxQuantity).WithMessage($"Opening stock cannot be more than {ItemRules.MaxQuantity:N0}.")
            .Must(q => ItemRules.HasAtMostDecimals(q, ItemRules.QuantityDecimals))
                .WithMessage($"Quantity can have at most {ItemRules.QuantityDecimals} decimal places.");

        RuleFor(x => x.OpeningStock)
            .Equal(0).WithMessage("A service is not counted in stock, so its opening stock must be 0.")
            .When(x => !x.TracksStock);
    }
}

public sealed class UpdateItemRequestValidator : AbstractValidator<UpdateItemRequest>
{
    public UpdateItemRequestValidator()
    {
        Include(new ItemProfileFieldsValidator());

        RuleFor(x => x.RowVersion)
            .Must(RowVersionIsValid)
            .WithMessage("rowVersion is required. Use the value returned by the last GET of this item.");
    }

    private static bool RowVersionIsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        Span<byte> buffer = stackalloc byte[16];
        return Convert.TryFromBase64String(value, buffer, out var written) && written == 8; // SQL rowversion = 8 bytes
    }
}

public sealed class ItemListQueryValidator : AbstractValidator<ItemListQuery>
{
    public ItemListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(CustomerRules.SearchMaxLength);
        RuleFor(x => x.SearchIn).IsInEnum();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.Stock).IsInEnum();
        RuleFor(x => x.SortBy).IsInEnum();
        RuleFor(x => x.SortDirection).IsInEnum();
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, CustomerRules.MaxPageSize);
    }
}

/// <summary>Quantity and date rules shared by receive and adjust.</summary>
internal static class StockRules
{
    public static IRuleBuilderOptions<T, decimal> ValidQuantity<T>(this IRuleBuilderInitial<T, decimal> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Quantity must be greater than 0.")
            .LessThanOrEqualTo(ItemRules.MaxQuantity).WithMessage($"Quantity cannot be more than {ItemRules.MaxQuantity:N0}.")
            .Must(q => ItemRules.HasAtMostDecimals(q, ItemRules.QuantityDecimals))
                .WithMessage($"Quantity can have at most {ItemRules.QuantityDecimals} decimal places.");

    /// <summary>Optional date: if given, it must be between 2000-01-01 and today (Indian time).</summary>
    public static IRuleBuilderOptions<T, DateOnly?> ValidOptionalDate<T>(this IRuleBuilder<T, DateOnly?> rule, TimeProvider clock) =>
        rule.Must(d => d is null || d.Value >= ItemRules.EarliestDate)
                .WithMessage($"Date must be on or after {ItemRules.EarliestDate:yyyy-MM-dd}.")
            .Must(d => d is null || d.Value <= BusinessDate.Today(clock))
                .WithMessage("Date cannot be in the future.");
}

public sealed class ReceiveStockRequestValidator : AbstractValidator<ReceiveStockRequest>
{
    public ReceiveStockRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Quantity).ValidQuantity();
        RuleFor(x => x.Date).ValidOptionalDate(clock);
        RuleFor(x => x.Note)
            .MaximumLength(LedgerRules.ReasonMaxLength)
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Note contains invalid characters.");
    }
}

public sealed class AdjustStockRequestValidator : AbstractValidator<AdjustStockRequest>
{
    public AdjustStockRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Direction).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("direction is required: 'Increase' or 'Decrease'.")
            .IsInEnum().WithMessage("direction must be 'Increase' or 'Decrease'.");
        RuleFor(x => x.Quantity).ValidQuantity();
        RuleFor(x => x.Date).ValidOptionalDate(clock);
        RuleFor(x => x.Reason).MeaningfulReason();
    }
}

public sealed class StockMovementQueryValidator : AbstractValidator<StockMovementQuery>
{
    public StockMovementQueryValidator()
    {
        RuleFor(x => x.To)
            .Must((q, to) => q.From is null || to is null || q.From <= to)
            .WithMessage("'to' must be on or after 'from'.");
        RuleForEach(x => x.Types).IsInEnum();
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, LedgerRules.MaxPageSize);
    }
}

public sealed class CreateCategoryRequestValidator : AbstractValidator<CreateCategoryRequest>
{
    public CreateCategoryRequestValidator() => CategoryName.Apply(RuleFor(x => x.Name));
}

public sealed class UpdateCategoryRequestValidator : AbstractValidator<UpdateCategoryRequest>
{
    public UpdateCategoryRequestValidator() => CategoryName.Apply(RuleFor(x => x.Name));
}

internal static class CategoryName
{
    public static void Apply<T>(IRuleBuilderInitial<T, string> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Category name is required.")
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Name contains invalid characters.")
            .Must(n => TextInput.CleanLine(n)!.Length is >= ItemRules.CategoryNameMinLength and <= ItemRules.CategoryNameMaxLength)
                .WithMessage($"Name must be {ItemRules.CategoryNameMinLength}-{ItemRules.CategoryNameMaxLength} characters.");
}
