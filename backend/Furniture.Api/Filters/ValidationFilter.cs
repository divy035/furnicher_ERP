using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace Furniture.Api.Filters;

/// <summary>
/// Runs before every controller action. For each request body that has a FluentValidation
/// validator (e.g. CreateUserRequestValidator), it validates the input on the SERVER and
/// returns 400 with field-by-field errors if anything is wrong.
/// </summary>
internal sealed class ValidationFilter(IServiceProvider services, ProblemDetailsFactory problemDetailsFactory)
    : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null)
            {
                continue;
            }

            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (services.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var result = await validator.ValidateAsync(
                new ValidationContext<object>(argument), context.HttpContext.RequestAborted);
            foreach (var error in result.Errors)
            {
                context.ModelState.AddModelError(ToCamelCase(error.PropertyName), error.ErrorMessage);
            }
        }

        if (!context.ModelState.IsValid)
        {
            var problem = problemDetailsFactory.CreateValidationProblemDetails(context.HttpContext, context.ModelState);
            context.Result = new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
            return;
        }

        await next();
    }

    /// <summary>"Lines[0].UnitPrice" → "lines[0].unitPrice": every part of the path, not only the first.</summary>
    private static string ToCamelCase(string name) =>
        string.IsNullOrEmpty(name)
            ? name
            : string.Join('.', name.Split('.').Select(part =>
                part.Length == 0 ? part : char.ToLowerInvariant(part[0]) + part[1..]));
}
