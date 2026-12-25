using Furniture.Infrastructure.Identity;

namespace Furniture.Api.Services;

/// <summary>
/// Runs <see cref="RefreshTokenCleanup"/> once a day in the background (first run about a minute after
/// the server starts). A failure is only logged — it never stops the server. Can be switched off
/// with "Maintenance:RefreshTokenCleanup" = false (read when the server starts).
/// </summary>
internal sealed class RefreshTokenCleanupService(
    IServiceScopeFactory scopeFactory, IConfiguration configuration, ILogger<RefreshTokenCleanupService> logger)
    : BackgroundService
{
    internal static readonly TimeSpan FirstRunDelay = TimeSpan.FromMinutes(1);
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Maintenance:RefreshTokenCleanup", true))
        {
            logger.LogInformation("Refresh-token cleanup is switched off (Maintenance:RefreshTokenCleanup=false).");
            return;
        }

        try
        {
            await Task.Delay(FirstRunDelay, stoppingToken);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                await RunOnceAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The server is shutting down.
        }
    }

    internal async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var removed = await scope.ServiceProvider.GetRequiredService<RefreshTokenCleanup>()
                .DeleteLongExpiredAsync(cancellationToken);
            logger.LogInformation("Refresh-token cleanup removed {Count} long-expired token(s).", removed);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Refresh-token cleanup failed; it will try again tomorrow.");
        }
    }
}
