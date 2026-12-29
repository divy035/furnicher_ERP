namespace Furniture.Application.Common;

/// <summary>
/// An expected, user-facing error. The global error handler turns it into a
/// problem-details response with the given status code and a SAFE message.
/// Never put internal details (SQL, stack traces, secrets) in the message.
/// </summary>
public abstract class AppException(int statusCode, string title, string detail) : Exception(detail)
{
    public int StatusCode { get; } = statusCode;
    public string Title { get; } = title;

    /// <summary>
    /// Optional machine-readable reason (see <see cref="ErrorCodes"/>), sent to the client as the
    /// problem-details field <c>code</c>. Lets the screen react to a specific case (for example offer
    /// "save anyway" for a duplicate phone) without reading the human-readable message.
    /// </summary>
    public string? Code { get; init; }
}

/// <summary>Stable error codes the frontend can rely on. Never rename one that has shipped.</summary>
public static class ErrorCodes
{
    /// <summary>409: another customer already uses this phone number (can be overridden with allowDuplicatePhone).</summary>
    public const string DuplicatePhone = "duplicate_phone";

    /// <summary>409: the record was changed by someone else after it was loaded (reload and try again).</summary>
    public const string ChangedByAnotherUser = "stale_data";

    /// <summary>409: the quotation already has an active invoice (it cannot be invoiced again or edited).</summary>
    public const string AlreadyInvoiced = "already_invoiced";
}

/// <summary>404 — the requested record does not exist.</summary>
public sealed class NotFoundException(string detail)
    : AppException(404, "Not found", detail);

/// <summary>403 — logged in, but this role may not do this specific thing (e.g. Staff setting a cost price).</summary>
public sealed class ForbiddenException(string detail)
    : AppException(403, "Not allowed", detail);

/// <summary>409 — conflicts with existing data (e.g. duplicate user name).</summary>
public sealed class ConflictException(string detail)
    : AppException(409, "Conflict", detail);

/// <summary>400 — the request breaks a business rule (e.g. deactivating the last admin).</summary>
public sealed class BusinessRuleException(string detail)
    : AppException(400, "Request not allowed", detail);

/// <summary>400 — one or more fields are invalid. Errors are keyed by field name.</summary>
public sealed class RequestValidationException(IDictionary<string, string[]> errors)
    : AppException(400, "One or more validation errors occurred.", "Please correct the highlighted fields.")
{
    public IDictionary<string, string[]> Errors { get; } = errors;

    public RequestValidationException(string field, string message)
        : this(new Dictionary<string, string[]> { [field] = [message] })
    {
    }
}
