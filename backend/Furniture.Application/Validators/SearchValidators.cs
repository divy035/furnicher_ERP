using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Search;

namespace Furniture.Application.Validators;

public static class SearchRules
{
    /// <summary>One letter would match almost everything; two is the least that narrows the list.</summary>
    public const int MinLength = 2;
}

public sealed class SearchQueryValidator : AbstractValidator<SearchQuery>
{
    public SearchQueryValidator()
    {
        RuleFor(x => x.Q).Cascade(CascadeMode.Stop)
            .Must(q => !TextInput.HasControlCharacters(q)).WithMessage("The search text contains invalid characters.")
            .Must(q => (TextInput.CleanLine(q)?.Length ?? 0) >= SearchRules.MinLength)
                .WithMessage($"Type at least {SearchRules.MinLength} characters to search.")
            .Must(q => TextInput.CleanLine(q)!.Length <= CustomerRules.SearchMaxLength)
                .WithMessage($"The search text must be at most {CustomerRules.SearchMaxLength} characters.");
    }
}
