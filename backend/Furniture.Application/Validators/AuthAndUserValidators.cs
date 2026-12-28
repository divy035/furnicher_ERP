using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Auth;
using Furniture.Application.DTOs.Users;

namespace Furniture.Application.Validators;

/// <summary>Password length limits. Complexity (upper/lower/digit) is also enforced by Identity.</summary>
internal static class PasswordRules
{
    public const int MinLength = 10;
    public const int MaxLength = 128;

    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty()
            .Length(MinLength, MaxLength)
            .Matches("[A-Z]").WithMessage("Password must contain an uppercase letter (A-Z).")
            .Matches("[a-z]").WithMessage("Password must contain a lowercase letter (a-z).")
            .Matches("[0-9]").WithMessage("Password must contain a digit (0-9).");
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.UserName).NotEmpty().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordRules.MaxLength);
        RuleFor(x => x.TenantCode).MaximumLength(TenantRules.CodeMaxLength);
    }
}

/// <summary>Rules for tenant (business) codes and names.</summary>
public static class TenantRules
{
    public const int CodeMinLength = 3;
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 200;

    /// <summary>Stored form of a login code: trimmed, lower-case ("  OM-Interior " → "om-interior").</summary>
    public static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToLowerInvariant();

    public static bool IsValidCode(string normalized) =>
        normalized.Length is >= CodeMinLength and <= CodeMaxLength &&
        System.Text.RegularExpressions.Regex.IsMatch(normalized, "^[a-z0-9]([a-z0-9-]*[a-z0-9])?$");

    public const string CodeHint = "Business code must be 3-30 characters: lower-case letters, digits and '-' (e.g. om-interior).";
}

public sealed class CreateTenantRequestValidator : AbstractValidator<DTOs.Tenants.CreateTenantRequest>
{
    public CreateTenantRequestValidator()
    {
        RuleFor(x => x.Code).Must(c => TenantRules.IsValidCode(TenantRules.NormalizeCode(c))).WithMessage(TenantRules.CodeHint);
        RuleFor(x => x.Name).Cascade(CascadeMode.Stop)
            .Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Business name is required.")
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Name contains invalid characters.")
            .Must(n => TextInput.CleanLine(n)!.Length is >= 2 and <= TenantRules.NameMaxLength)
                .WithMessage($"Business name must be 2-{TenantRules.NameMaxLength} characters.");
        RuleFor(x => x.AdminUserName).NotEmpty().Length(3, 50)
            .Matches("^[a-zA-Z0-9._-]+$").WithMessage("User name may contain only letters, digits, dot, dash and underscore.");
        RuleFor(x => x.AdminFullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.AdminPassword).StrongPassword();
    }
}

public sealed class UpdateTenantRequestValidator : AbstractValidator<DTOs.Tenants.UpdateTenantRequest>
{
    public UpdateTenantRequestValidator()
    {
        RuleFor(x => x.Code).Must(c => TenantRules.IsValidCode(TenantRules.NormalizeCode(c))).WithMessage(TenantRules.CodeHint);
        RuleFor(x => x.Name).Cascade(CascadeMode.Stop)
            .Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Business name is required.")
            .Must(n => !TextInput.HasControlCharacters(n)).WithMessage("Name contains invalid characters.")
            .Must(n => TextInput.CleanLine(n)!.Length is >= 2 and <= TenantRules.NameMaxLength)
                .WithMessage($"Business name must be 2-{TenantRules.NameMaxLength} characters.");
        // The Admin fields are optional: empty = keep as is.
        RuleFor(x => x.AdminUserName!).Length(3, 50)
            .Matches("^[a-zA-Z0-9._-]+$").WithMessage("User name may contain only letters, digits, dot, dash and underscore.")
            .When(x => !string.IsNullOrWhiteSpace(x.AdminUserName));
        RuleFor(x => x.AdminFullName!).MaximumLength(100).When(x => !string.IsNullOrWhiteSpace(x.AdminFullName));
        RuleFor(x => x.AdminPassword!).StrongPassword().When(x => !string.IsNullOrEmpty(x.AdminPassword));
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(PasswordRules.MaxLength);
        RuleFor(x => x.NewPassword).StrongPassword()
            .NotEqual(x => x.CurrentPassword).WithMessage("New password must be different from the current password.");
    }
}

public sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.UserName).NotEmpty().Length(3, 50)
            .Matches("^[a-zA-Z0-9._-]+$").WithMessage("User name may contain only letters, digits, dot, dash and underscore.");
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Password).StrongPassword();
        RuleFor(x => x.Role).Must(Roles.IsValid).WithMessage("Role must be 'Admin' or 'Staff'.");
    }
}

public sealed class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Role).Must(Roles.IsValid).WithMessage("Role must be 'Admin' or 'Staff'.");
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.NewPassword).StrongPassword();
    }
}
