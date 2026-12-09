using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Furniture.Api.Filters;

/// <summary>
/// Makes EVERY error body use the standard problem-details content type, "application/problem+json".
/// Errors from the exception handler already did; validation errors and bad-request errors from MVC
/// (malformed JSON, wrong content type) came out as plain "application/json" because the controllers
/// are marked [Produces("application/json")]. The body shape was already the same; now the type is too,
/// so a client can recognise any error the same way.
/// Runs last (highest Order) so nothing else overwrites it.
/// </summary>
public sealed class ProblemContentTypeFilter : IAlwaysRunResultFilter, IOrderedFilter
{
    public int Order => int.MaxValue;

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is ObjectResult { Value: ProblemDetails } result)
        {
            result.ContentTypes.Clear();
            result.ContentTypes.Add("application/problem+json");
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
