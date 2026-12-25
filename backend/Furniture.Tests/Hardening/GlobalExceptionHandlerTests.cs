using System.Data.Common;
using Furniture.Api.Middleware;
using Furniture.Application.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Furniture.Tests.Hardening;

/// <summary>
/// Tests the error handler on its own. Kestrel's 1 MB body limit does not exist in the in-memory test server,
/// so the "request too large" case is checked by giving the handler the exception Kestrel would throw.
/// (The real 413 was also checked against a running Kestrel server.)
/// </summary>
public class GlobalExceptionHandlerTests
{
    private sealed class CapturingProblemDetailsService : IProblemDetailsService
    {
        public ProblemDetails? Written { get; private set; }

        public ValueTask WriteAsync(ProblemDetailsContext context)
        {
            Written = context.ProblemDetails;
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context)
        {
            Written = context.ProblemDetails;
            return ValueTask.FromResult(true);
        }
    }

    private static async Task<(int Status, ProblemDetails Problem)> HandleAsync(Exception exception)
    {
        var service = new CapturingProblemDetailsService();
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance, service);
        var context = new DefaultHttpContext();

        var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        Assert.True(handled);
        Assert.NotNull(service.Written);
        return (context.Response.StatusCode, service.Written!);
    }

    [Fact]
    public async Task Request_body_too_large_is_413_not_a_server_error()
    {
        var (status, problem) = await HandleAsync(
            new BadHttpRequestException("Request body too large. The max request body size is 1048576 bytes.", StatusCodes.Status413PayloadTooLarge));

        Assert.Equal(413, status);
        Assert.Equal(413, problem.Status);
        Assert.Equal("The request is too large.", problem.Title);
        // Our own wording only: nothing from the original exception message is echoed back.
        Assert.DoesNotContain("1048576", problem.Detail);
    }

    [Fact]
    public async Task Malformed_request_is_400_with_a_generic_message()
    {
        var (status, problem) = await HandleAsync(new BadHttpRequestException("Invalid request line: 'secret internal text'", StatusCodes.Status400BadRequest));

        Assert.Equal(400, status);
        Assert.DoesNotContain("secret internal text", problem.Detail);
        Assert.DoesNotContain("secret internal text", problem.Title);
    }

    [Fact]
    public async Task Unexpected_exceptions_are_500_without_internal_details()
    {
        var (status, problem) = await HandleAsync(new InvalidOperationException("connection string is Server=prod;Password=hunter2"));

        Assert.Equal(500, status);
        Assert.DoesNotContain("hunter2", problem.Detail);
        Assert.DoesNotContain("hunter2", problem.Title);
    }

    [Fact]
    public async Task Expected_business_errors_keep_their_own_status()
    {
        var (status, problem) = await HandleAsync(new ConflictException("Already done."));

        Assert.Equal(409, status);
        Assert.Equal("Already done.", problem.Detail);
        Assert.False(problem.Extensions.ContainsKey("code")); // no code unless the error has one
    }

    [Fact]
    public async Task A_machine_readable_code_is_passed_on_to_the_client()
    {
        var (_, problem) = await HandleAsync(new ConflictException("Phone used.") { Code = ErrorCodes.DuplicatePhone });

        Assert.Equal("duplicate_phone", problem.Extensions["code"]);
    }

    // ---- the browser gave up on the request (clicked another link, reloaded) -------------------------------

    /// <summary>Stands in for SqlException (its constructor is not public): it is a <see cref="DbException"/> too.</summary>
    private sealed class FakeDbException(string message) : DbException(message);

    private sealed class CapturingLogger : ILogger<GlobalExceptionHandler>
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Levels.Add(logLevel);
    }

    private static async Task<(int Status, ProblemDetails? Written, List<LogLevel> Logged)> HandleAbortedAsync(Exception exception, bool clientGaveUp)
    {
        var service = new CapturingProblemDetailsService();
        var logger = new CapturingLogger();
        var handler = new GlobalExceptionHandler(logger, service);
        var context = new DefaultHttpContext();
        if (clientGaveUp)
        {
            using var source = new CancellationTokenSource();
            await source.CancelAsync();
            context.RequestAborted = source.Token;
        }

        var handled = await handler.TryHandleAsync(context, exception, CancellationToken.None);

        Assert.True(handled);
        return (context.Response.StatusCode, service.Written, logger.Levels);
    }

    [Fact]
    public async Task A_database_cancellation_after_the_client_left_is_not_logged_as_an_error()
    {
        // SqlClient says "Operation cancelled by user" with a SqlException when the browser drops the request.
        var (status, written, logged) = await HandleAbortedAsync(new FakeDbException("Operation cancelled by user."), clientGaveUp: true);

        Assert.Equal(499, status);
        Assert.Null(written); // nobody is listening, so no body is written
        Assert.DoesNotContain(LogLevel.Error, logged);
        Assert.DoesNotContain(LogLevel.Critical, logged);
    }

    [Fact]
    public async Task A_wrapped_database_cancellation_after_the_client_left_is_not_logged_as_an_error()
    {
        // EF Core sometimes wraps the SqlException ("An exception has been raised that is likely due to a transient failure").
        var wrapped = new InvalidOperationException("likely due to a transient failure",
            new FakeDbException("The request failed to run because the batch is aborted. Operation cancelled by user."));
        var (status, written, logged) = await HandleAbortedAsync(wrapped, clientGaveUp: true);

        Assert.Equal(499, status);
        Assert.Null(written);
        Assert.DoesNotContain(LogLevel.Error, logged);
    }

    [Fact]
    public async Task A_wrapped_database_failure_while_the_client_is_still_there_is_still_a_logged_500()
    {
        var wrapped = new InvalidOperationException("likely due to a transient failure", new FakeDbException("Cannot open database"));
        var (status, _, logged) = await HandleAbortedAsync(wrapped, clientGaveUp: false);

        Assert.Equal(500, status);
        Assert.Contains(LogLevel.Error, logged);
    }

    [Fact]
    public async Task A_plain_cancellation_after_the_client_left_is_not_logged_as_an_error()
    {
        var (status, written, logged) = await HandleAbortedAsync(new OperationCanceledException(), clientGaveUp: true);

        Assert.Equal(499, status);
        Assert.Null(written);
        Assert.DoesNotContain(LogLevel.Error, logged);
    }

    [Fact]
    public async Task A_database_failure_while_the_client_is_still_there_is_still_a_logged_500()
    {
        var (status, written, logged) = await HandleAbortedAsync(new FakeDbException("Cannot open database"), clientGaveUp: false);

        Assert.Equal(500, status);
        Assert.NotNull(written);
        Assert.Contains(LogLevel.Error, logged);
    }

    [Fact]
    public async Task A_real_bug_is_still_an_error_even_if_the_client_also_left()
    {
        var (status, _, logged) = await HandleAbortedAsync(new InvalidOperationException("a genuine bug"), clientGaveUp: true);

        Assert.Equal(500, status);
        Assert.Contains(LogLevel.Error, logged);
    }
}
