using Furniture.Application.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Furniture.Api.Middleware;

/// <summary>
/// Catches errors and returns a SAFE problem-details response (Security requirement #10).
/// - Expected errors (<see cref="AppException"/>: not found, conflict, rule broken, invalid input)
///   return their own status code and user-friendly message.
/// - Anything else is logged in full on the server and the client gets a generic 500 message
///   with no stack trace, SQL, connection string or other internals.
/// </summary>
internal sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ProblemDetails problem;

        switch (exception)
        {
            case RequestValidationException validation:
                problem = new HttpValidationProblemDetails(validation.Errors)
                {
                    Status = validation.StatusCode,
                    Title = validation.Title,
                    Detail = validation.Message
                };
                break;

            case AppException app:
                logger.LogInformation("Request rejected ({Status}): {Title}", app.StatusCode, app.Title);
                problem = new ProblemDetails { Status = app.StatusCode, Title = app.Title, Detail = app.Message };
                break;

            default:
                // Full exception goes to the server log only. The trace id lets an admin
                // match a user's error report to the exact log line.
                logger.LogError(
                    exception,
                    "Unhandled exception for {Method} {Path}. TraceId: {TraceId}",
                    httpContext.Request.Method,
                    httpContext.Request.Path,
                    httpContext.TraceIdentifier);
                problem = new ProblemDetails
                {
                    Status = StatusCodes.Status500InternalServerError,
                    Title = "An unexpected error occurred.",
                    Detail = "Please try again. If the problem continues, contact the administrator."
                };
                break;
        }

        httpContext.Response.StatusCode = problem.Status ?? StatusCodes.Status500InternalServerError;

        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem
            // Exception is deliberately NOT passed here, so it is never serialized.
        });
    }
}
