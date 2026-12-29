using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Quotations;
using Furniture.Application.DTOs.Settings;

namespace Furniture.Application.Validators;

public static class QuotationRules
{
    public const int MaxLines = 100;
    public const int DescriptionMaxLength = 200;
    public const int ToNameMaxLength = 200;
    public const int ToAddressMaxLength = 500;
    public const int TermsMaxLength = 2000;
    /// <summary>Largest size accepted in one direction: 10,000 inches (≈ 833 ft) — guards against typos.</summary>
    public const decimal MaxInches = 10_000m;
    public const int SizeDecimals = 2;
    public const int MaxNangs = 10_000;

    /// <summary>Printed when the user leaves the terms empty (from the business's own quotation).</summary>
    public const string DefaultTerms = "Final billing as per actual measurement on site.";
}

public sealed class QuotationLineRequestValidator : AbstractValidator<QuotationLineRequest>
{
    public QuotationLineRequestValidator()
    {
        RuleFor(x => x.Description).Cascade(CascadeMode.Stop)
            .Must(d => !string.IsNullOrWhiteSpace(d)).WithMessage("Enter the item name.")
            .Must(d => !TextInput.HasControlCharacters(d)).WithMessage("Item name contains invalid characters.")
            .Must(d => TextInput.CleanLine(d)!.Length <= QuotationRules.DescriptionMaxLength)
                .WithMessage($"Item name must be at most {QuotationRules.DescriptionMaxLength} characters.");

        RuleFor(x => x.LengthInch).ValidInches("Length");
        RuleFor(x => x.WidthInch).ValidInches("Width");
        RuleFor(x => x.DepthInch ?? 1m).ValidInches("Depth")
            .OverridePropertyName("depthInch")
            .When(x => x.DepthInch is not null);

        RuleFor(x => x.Nangs)
            .InclusiveBetween(1, QuotationRules.MaxNangs)
            .WithMessage($"Nangs must be between 1 and {QuotationRules.MaxNangs:N0}.");

        RuleFor(x => x.Rate).Cascade(CascadeMode.Stop)
            .GreaterThanOrEqualTo(0).WithMessage("Rate cannot be negative.")
            .LessThanOrEqualTo(ItemRules.MaxPrice).WithMessage($"Rate cannot be more than ₹{ItemRules.MaxPrice:N2}.")
            .Must(r => ItemRules.HasAtMostDecimals(r, 2)).WithMessage("Rate can have at most 2 decimal places (paise).");
    }
}

internal static class QuotationSizeRules
{
    public static IRuleBuilderOptions<T, decimal> ValidInches<T>(this IRuleBuilderInitial<T, decimal> rule, string name) =>
        rule.Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage($"{name} must be greater than 0.")
            .LessThanOrEqualTo(QuotationRules.MaxInches).WithMessage($"{name} cannot be more than {QuotationRules.MaxInches:N0} inches.")
            .Must(v => ItemRules.HasAtMostDecimals(v, QuotationRules.SizeDecimals))
                .WithMessage($"{name} can have at most {QuotationRules.SizeDecimals} decimal places.");
}

public sealed class SaveQuotationRequestValidator : AbstractValidator<SaveQuotationRequest>
{
    public SaveQuotationRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.QuotationDate).ValidOptionalDate(clock);

        RuleFor(x => x.ToName).Cascade(CascadeMode.Stop)
            .Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Enter the party name (To).")
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Name contains invalid characters.")
            .Must(n => TextInput.CleanLine(n)!.Length <= QuotationRules.ToNameMaxLength)
                .WithMessage($"Name must be at most {QuotationRules.ToNameMaxLength} characters.");

        RuleFor(x => x.ToAddress)
            .Must(a => (TextInput.CleanMultiline(a)?.Length ?? 0) <= QuotationRules.ToAddressMaxLength)
                .WithMessage($"Address must be at most {QuotationRules.ToAddressMaxLength} characters.")
            .Must(a => !TextInput.HasControlCharacters(a, allowLineBreaks: true)).WithMessage("Address contains invalid characters.");

        RuleFor(x => x.ToPhone)
            .Must(p => PhoneNumber.TryNormalize(p, out _)).WithMessage(PhoneNumber.FormatHint)
            .When(x => !string.IsNullOrWhiteSpace(x.ToPhone));

        RuleFor(x => x.Lines).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Add at least one item line.")
            .Must(l => l.Count > 0).WithMessage("Add at least one item line.")
            .Must(l => l.Count <= QuotationRules.MaxLines).WithMessage($"A quotation can have at most {QuotationRules.MaxLines} lines.");

        // No "stop at first failure" here: the user sees the mistakes of every line at once.
        RuleForEach(x => x.Lines)
            .NotNull().WithMessage("A line cannot be empty.")
            .SetValidator(new QuotationLineRequestValidator());

        RuleFor(x => x.Terms)
            .Must(t => (TextInput.CleanMultiline(t)?.Length ?? 0) <= QuotationRules.TermsMaxLength)
                .WithMessage($"Terms must be at most {QuotationRules.TermsMaxLength} characters.")
            .Must(t => !TextInput.HasControlCharacters(t, allowLineBreaks: true)).WithMessage("Terms contain invalid characters.");
    }
}

public sealed class QuotationListQueryValidator : AbstractValidator<QuotationListQuery>
{
    public QuotationListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(CustomerRules.SearchMaxLength);
        RuleFor(x => x.SearchIn).IsInEnum();
        RuleFor(x => x.SortBy).IsInEnum();
        RuleFor(x => x.SortDirection).IsInEnum();
        RuleFor(x => x.To)
            .Must((q, to) => q.From is null || to is null || q.From <= to)
            .WithMessage("'to' must be on or after 'from'.");
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, CustomerRules.MaxPageSize);
    }
}

public sealed class UpdateBusinessProfileRequestValidator : AbstractValidator<UpdateBusinessProfileRequest>
{
    public UpdateBusinessProfileRequestValidator()
    {
        RuleFor(x => x.BusinessName).Cascade(CascadeMode.Stop)
            .Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Business name is required.")
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Name contains invalid characters.")
            .Must(n => TextInput.CleanLine(n)!.Length is >= 2 and <= 200).WithMessage("Business name must be 2-200 characters.");

        RuleFor(x => x.OwnerName).OptionalLine("Owner name", 200);
        RuleFor(x => x.Tagline).OptionalLine("Tagline", 200);

        RuleFor(x => x.Phone)
            .Must(p => PhoneNumber.TryNormalize(p, out _)).WithMessage(PhoneNumber.FormatHint)
            .When(x => !string.IsNullOrWhiteSpace(x.Phone));

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("Enter a valid email address.")
            .MaximumLength(CustomerRules.EmailMaxLength)
            .When(x => !string.IsNullOrWhiteSpace(x.Email));

        RuleFor(x => x.Address)
            .Must(a => (TextInput.CleanMultiline(a)?.Length ?? 0) <= CustomerRules.AddressMaxLength)
                .WithMessage($"Address must be at most {CustomerRules.AddressMaxLength} characters.")
            .Must(a => !TextInput.HasControlCharacters(a, allowLineBreaks: true)).WithMessage("Address contains invalid characters.");

        RuleFor(x => x.GstNumber)
            .Must(g => BusinessProfileRules.IsValidGstNumber(BusinessProfileRules.NormalizeGst(g)))
                .WithMessage("Enter a valid 15-character GSTIN (e.g. 24ABCDE1234F1Z5), or leave it empty.")
            .When(x => !string.IsNullOrWhiteSpace(x.GstNumber));
    }
}

public static class BusinessProfileRules
{
    public static string? NormalizeGst(string? gst) =>
        string.IsNullOrWhiteSpace(gst) ? null : gst.Trim().Replace(" ", string.Empty).ToUpperInvariant();

    /// <summary>GSTIN shape: 2-digit state code, PAN (5 letters, 4 digits, 1 letter), entity no., 'Z', check char.</summary>
    public static bool IsValidGstNumber(string? gst) =>
        gst is not null && System.Text.RegularExpressions.Regex.IsMatch(gst, "^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$");
}

public sealed class ConvertQuotationRequestValidator : AbstractValidator<ConvertQuotationRequest>
{
    public ConvertQuotationRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.CustomerId).NotEmpty().WithMessage("Choose a customer.");
        RuleFor(x => x.ItemId).NotEmpty().WithMessage("Choose the work item to bill.");
        RuleFor(x => x.InvoiceDate).ValidOptionalDate(clock);
    }
}

internal static class OptionalLineRules
{
    public static IRuleBuilderOptions<T, string?> OptionalLine<T>(this IRuleBuilderInitial<T, string?> rule, string name, int max) =>
        rule.Must(v => !TextInput.HasControlCharacters(v)).WithMessage($"{name} contains invalid characters.")
            .Must(v => (TextInput.CleanLine(v)?.Length ?? 0) <= max).WithMessage($"{name} must be at most {max} characters.");
}
