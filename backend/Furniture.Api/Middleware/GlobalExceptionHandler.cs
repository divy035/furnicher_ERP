using System.Data.Common;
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
    /// <summary>Not an official HTTP code; the common name for "the client closed the connection first".</summary>
    private const int ClientClosedRequestStatusCode = 499;

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // The browser gave up on the request (clicked another link, reloaded, closed the tab). SqlClient reports
        // that as a SqlException ("Operation cancelled by user"), not as an OperationCanceledException, so it
        // would be logged as a server error with a stack trace. Nobody is waiting for an answer, so it is not an
        // error. Only cancellation-type exceptions are treated this way: any other exception is still a real error.
        // EF Core sometimes wraps that SqlException in an InvalidOperationException ("likely due to a transient
        // failure"), so the inner exception is checked as well.
        if (httpContext.RequestAborted.IsCancellationRequested &&
            (exception is OperationCanceledException or DbException ||
             exception is InvalidOperationException { InnerException: DbException }))
        {
            logger.LogInformation("Request cancelled by the client: {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
            httpContext.Response.StatusCode = ClientClosedRequestStatusCode;
            return true;
        }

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
                if (app.Code is not null)
                {
                    problem.Extensions["code"] = app.Code;
                }
                break;

            case BadHttpRequestException badRequest:
                // Kestrel rejects the request itself: body larger than the limit (413), malformed
                // request (400), timeout (408) ... This is the CLIENT's problem, not a server error.
                // Our own wording is used, so no internal detail is echoed back.
                var status = badRequest.StatusCode is >= 400 and < 500
                    ? badRequest.StatusCode
                    : StatusCodes.Status400BadRequest;
                logger.LogInformation("Request rejected by the server ({Status}) for {Method} {Path}.",
                    status, httpContext.Request.Method, httpContext.Request.Path);
                problem = new ProblemDetails
                {
                    Status = status,
                    Title = status == StatusCodes.Status413PayloadTooLarge
                        ? "The request is too large."
                        : "The request could not be processed.",
                    Detail = status == StatusCodes.Status413PayloadTooLarge
                        ? "The request body is larger than the allowed size (1 MB)."
                        : "The request was not valid. Please check it and try again."
                };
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
