using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Customers;

namespace Furniture.Application.Validators;

/// <summary>Field limits shared by create/update. They match the database column sizes.</summary>
public static class CustomerRules
{
    public const int NameMinLength = 2;
    public const int NameMaxLength = 200;
    public const int EmailMaxLength = 256;
    public const int AddressMaxLength = 500;
    public const int NotesMaxLength = 1000;
    public const int OpeningBalanceNoteMaxLength = 200;
    public const int SearchMaxLength = 100;
    public const int MaxPageSize = 100;

    /// <summary>Largest opening balance accepted (₹99,99,99,999.99) — guards against typing mistakes.</summary>
    public const decimal MaxOpeningBalance = 999_999_999.99m;
    public static readonly DateOnly EarliestOpeningBalanceDate = new(2000, 1, 1);
}

/// <summary>Name, phone, email, address and notes rules — shared by create and update.</summary>
public sealed class CustomerProfileFieldsValidator : AbstractValidator<ICustomerProfileFields>
{
    public CustomerProfileFieldsValidator()
    {
        // Cascade(Stop): report only the first problem per field (e.g. "required", not also "too short").
        RuleFor(x => x.Name).Cascade(CascadeMode.Stop)
            .Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Customer name is required.")
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Name contains invalid characters.")
            .Must(n => TextInput.CleanLine(n)!.Length is >= CustomerRules.NameMinLength and <= CustomerRules.NameMaxLength)
                .WithMessage($"Name must be {CustomerRules.NameMinLength}-{CustomerRules.NameMaxLength} characters.")
            .Must(n => n.Any(char.IsLetter)).WithMessage("Name must contain at least one letter.");

        RuleFor(x => x.Phone).Cascade(CascadeMode.Stop)
            .Must(p => !string.IsNullOrWhiteSpace(p)).WithMessage("Phone number is required.")
            .Must(p => PhoneNumber.TryNormalize(p, out _)).WithMessage(PhoneNumber.FormatHint);

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("Enter a valid email address.")
            .MaximumLength(CustomerRules.EmailMaxLength)
            .When(x => !string.IsNullOrWhiteSpace(x.Email));

        RuleFor(x => x.Address)
            .Must(a => (TextInput.CleanMultiline(a)?.Length ?? 0) <= CustomerRules.AddressMaxLength)
                .WithMessage($"Address must be at most {CustomerRules.AddressMaxLength} characters.")
            .Must(a => !TextInput.HasControlCharacters(a, allowLineBreaks: true)).WithMessage("Address contains invalid characters.");

        RuleFor(x => x.Notes)
            .Must(n => (TextInput.CleanMultiline(n)?.Length ?? 0) <= CustomerRules.NotesMaxLength)
                .WithMessage($"Notes must be at most {CustomerRules.NotesMaxLength} characters.")
            .Must(n => !TextInput.HasControlCharacters(n, allowLineBreaks: true)).WithMessage("Notes contain invalid characters.");
    }
}

public sealed class CreateCustomerRequestValidator : AbstractValidator<CreateCustomerRequest>
{
    public CreateCustomerRequestValidator(TimeProvider clock)
    {
        Include(new CustomerProfileFieldsValidator());

        RuleFor(x => x.OpeningBalance!)
            .SetValidator(new OpeningBalanceRequestValidator(clock))
            .When(x => x.OpeningBalance is not null);
    }
}

public sealed class UpdateCustomerRequestValidator : AbstractValidator<UpdateCustomerRequest>
{
    public UpdateCustomerRequestValidator()
    {
        Include(new CustomerProfileFieldsValidator());

        RuleFor(x => x.RowVersion)
            .Must(BeRowVersion)
            .WithMessage("rowVersion is required. Use the value returned by the last GET of this customer.");
    }

    private static bool BeRowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }
        Span<byte> buffer = stackalloc byte[16];
        return Convert.TryFromBase64String(value, buffer, out var written) && written == 8; // SQL rowversion = 8 bytes
    }
}

public sealed class OpeningBalanceRequestValidator : AbstractValidator<OpeningBalanceRequest>
{
    public OpeningBalanceRequestValidator(TimeProvider clock)
    {
        RuleFor(x => x.Amount).Cascade(CascadeMode.Stop)
            .GreaterThan(0).WithMessage("Opening balance amount must be greater than ₹0.")
            .LessThanOrEqualTo(CustomerRules.MaxOpeningBalance)
                .WithMessage($"Opening balance cannot be more than ₹{CustomerRules.MaxOpeningBalance:N2}.")
            .Must(a => decimal.Round(a, 2) == a).WithMessage("Amount can have at most 2 decimal places (paise).");

        RuleFor(x => x.Type).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Type is required: 'Due' (customer owes) or 'Advance' (customer paid in advance).")
            .IsInEnum().WithMessage("Type must be 'Due' or 'Advance'.");

        RuleFor(x => x.AsOfDate).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("asOfDate is required (the date the balance was carried forward).")
            .Must(d => d!.Value >= CustomerRules.EarliestOpeningBalanceDate)
                .WithMessage($"Date must be on or after {CustomerRules.EarliestOpeningBalanceDate:yyyy-MM-dd}.")
            .Must(d => d!.Value <= BusinessDate.Today(clock)).WithMessage("Opening balance date cannot be in the future.");

        RuleFor(x => x.Note)
            .MaximumLength(CustomerRules.OpeningBalanceNoteMaxLength)
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Note contains invalid characters.");
    }
}

public sealed class CustomerListQueryValidator : AbstractValidator<CustomerListQuery>
{
    public CustomerListQueryValidator()
    {
        RuleFor(x => x.Search).MaximumLength(CustomerRules.SearchMaxLength);
        RuleFor(x => x.SearchIn).IsInEnum();
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.SortBy).IsInEnum();
        RuleFor(x => x.SortDirection).IsInEnum();
        RuleFor(x => x.Page).InclusiveBetween(1, 100_000);
        RuleFor(x => x.PageSize).InclusiveBetween(1, CustomerRules.MaxPageSize);
    }
}
