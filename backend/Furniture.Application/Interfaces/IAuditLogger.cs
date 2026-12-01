namespace Furniture.Application.Interfaces;

/// <summary>
/// Writes audit log records ("who did what, when, from where").
/// NEVER pass passwords, tokens or other secrets in any argument.
/// </summary>
public interface IAuditLogger
{
    /// <summary>
    /// Adds an audit record to the current unit of work. It is saved together with the
    /// caller's other changes (same transaction) when the caller saves.
    /// </summary>
    void Add(string action, string? entityType = null, string? entityId = null, string? details = null,
        Guid? userId = null, string? userName = null);

    /// <summary>Adds an audit record and saves immediately.</summary>
    Task LogAsync(string action, string? entityType = null, string? entityId = null, string? details = null,
        Guid? userId = null, string? userName = null, CancellationToken cancellationToken = default);
}
