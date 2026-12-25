using Furniture.Api.Services;
using Furniture.Api.Setup;
using Furniture.Infrastructure.Data;
using Furniture.Infrastructure.Identity;
using Furniture.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Furniture.Tests.Production;

/// <summary>
/// Phase 12: the housekeeping job and the "migrate" command that production deployment relies on.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class MaintenanceTests(ApiFactory factory)
{
    // ---------------------------------------------------------------- old refresh tokens are cleaned up

    private static RefreshToken Token(Guid userId, DateTime nowUtc, TimeSpan expiredAgo, bool revoked = false) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        TokenHash = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
        FamilyId = Guid.NewGuid(),
        CreatedAtUtc = nowUtc - expiredAgo - TimeSpan.FromDays(7),
        ExpiresAtUtc = nowUtc - expiredAgo,
        RevokedAtUtc = revoked ? nowUtc - expiredAgo - TimeSpan.FromDays(1) : null,
        RevokedReason = revoked ? "Logout" : null
    };

    private async Task<(Guid UserId, Guid Old, Guid Recent, Guid StillValid, Guid RevokedButNotExpired)> ArrangeTokensAsync()
    {
        var user = await factory.CreateUserAsync();
        var now = DateTime.UtcNow;
        var old = Token(user.Id, now, TimeSpan.FromDays(31), revoked: true);          // expired 31 days ago -> removed
        var recent = Token(user.Id, now, TimeSpan.FromDays(29));                      // expired 29 days ago -> kept
        var valid = Token(user.Id, now, TimeSpan.FromDays(-3));                       // expires in 3 days   -> kept
        var revoked = Token(user.Id, now, TimeSpan.FromDays(-3), revoked: true);      // revoked, not yet expired -> kept

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            db.RefreshTokens.AddRange(old, recent, valid, revoked);
            await db.SaveChangesAsync();
        }
        return (user.Id, old.Id, recent.Id, valid.Id, revoked.Id);
    }

    private async Task<HashSet<Guid>> RemainingAsync(Guid userId)
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            return (await db.RefreshTokens.Where(t => t.UserId == userId).Select(t => t.Id).ToListAsync()).ToHashSet();
        }
    }

    [Fact]
    public async Task Cleanup_removes_only_tokens_that_expired_more_than_30_days_ago()
    {
        var arranged = await ArrangeTokensAsync();

        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var removed = await new RefreshTokenCleanup(db, TimeProvider.System).DeleteLongExpiredAsync(CancellationToken.None);
            Assert.True(removed >= 1);
        }

        var remaining = await RemainingAsync(arranged.UserId);
        Assert.DoesNotContain(arranged.Old, remaining);
        Assert.Contains(arranged.Recent, remaining);
        Assert.Contains(arranged.StillValid, remaining);
        Assert.Contains(arranged.RevokedButNotExpired, remaining);
    }

    [Fact]
    public async Task Cleanup_never_touches_ledger_sales_payments_or_customers()
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var before = (await db.Customers.CountAsync(), await db.LedgerEntries.CountAsync(),
                await db.Sales.CountAsync(), await db.Payments.CountAsync());

            await new RefreshTokenCleanup(db, TimeProvider.System).DeleteLongExpiredAsync(CancellationToken.None);

            var after = (await db.Customers.CountAsync(), await db.LedgerEntries.CountAsync(),
                await db.Sales.CountAsync(), await db.Payments.CountAsync());
            Assert.Equal(before, after);
        }
    }

    [Fact]
    public async Task The_background_job_runs_the_cleanup_through_the_real_services()
    {
        var arranged = await ArrangeTokensAsync();
        var job = new RefreshTokenCleanupService(factory.Services.GetRequiredService<IServiceScopeFactory>(), NoSettings,
            NullLogger<RefreshTokenCleanupService>.Instance);

        await job.RunOnceAsync(CancellationToken.None);

        Assert.DoesNotContain(arranged.Old, await RemainingAsync(arranged.UserId));
    }

    private sealed class BrokenScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => throw new InvalidOperationException("database is down");
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task A_failing_cleanup_is_logged_as_a_warning_and_never_crashes_the_server()
    {
        var logger = new CapturingLogger<RefreshTokenCleanupService>();
        var job = new RefreshTokenCleanupService(new BrokenScopeFactory(), NoSettings, logger);

        await job.RunOnceAsync(CancellationToken.None); // must not throw

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("cleanup failed"));
    }

    private static IConfiguration NoSettings => new ConfigurationBuilder().Build();

    [Fact]
    public async Task The_background_job_does_nothing_when_it_is_switched_off_in_the_settings()
    {
        var logger = new CapturingLogger<RefreshTokenCleanupService>();
        var settings = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Maintenance:RefreshTokenCleanup"] = "false" }).Build();
        var job = new RefreshTokenCleanupService(new BrokenScopeFactory(), settings, logger);

        await job.StartAsync(CancellationToken.None);
        await job.ExecuteTask!; // finishes at once instead of waiting a minute

        Assert.Contains(logger.Entries, e => e.Message.Contains("switched off"));
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Warning);
        await job.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task The_background_job_stops_quietly_when_the_server_shuts_down_before_the_first_run()
    {
        var job = new RefreshTokenCleanupService(factory.Services.GetRequiredService<IServiceScopeFactory>(), NoSettings,
            NullLogger<RefreshTokenCleanupService>.Instance);

        await job.StartAsync(new CancellationToken(canceled: true));
        await job.StopAsync(CancellationToken.None); // no exception = quiet shutdown
    }

    // ---------------------------------------------------------------- the "migrate" command

    private const string ThrowawayDatabase = "FurnitureBusiness_MigrateCommandTest";

    private static string ConnectionString(string database) =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={database};Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True";

    private WebApplicationFactory<Program> FactoryFor(string connectionString) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connectionString })));

    [Fact]
    public async Task Migrate_builds_a_brand_new_database_from_nothing_and_is_safe_to_run_again()
    {
        using var site = FactoryFor(ConnectionString(ThrowawayDatabase));
        await DropThrowawayDatabaseAsync(site);
        try
        {
            // 1st run: the database does not exist yet -> created and fully migrated.
            Assert.Equal(0, await MigrateCommand.RunAsync(site.Services));
            using (var scope = site.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.Empty(await db.Database.GetPendingMigrationsAsync());
                Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
                // The three fixed roles come from the migrations; there are no tenants, users, items,
                // customers, and no left-over single-business settings or counters.
                Assert.Equal(3, await db.Roles.CountAsync());
                Assert.Equal(0, await db.Tenants.CountAsync());
                Assert.Equal(0, await db.Users.IgnoreQueryFilters().CountAsync());
                Assert.Equal(0, await db.Customers.IgnoreQueryFilters().CountAsync());
                Assert.Equal(0, await db.Items.IgnoreQueryFilters().CountAsync());
                Assert.Equal(0, await db.BusinessSettings.IgnoreQueryFilters().CountAsync());
                Assert.Equal(0, await db.DocumentCounters.IgnoreQueryFilters().CountAsync());
            }

            // 2nd run: nothing to do, still succeeds, changes nothing.
            Assert.Equal(0, await MigrateCommand.RunAsync(site.Services));
        }
        finally
        {
            await DropThrowawayDatabaseAsync(site);
        }
    }

    [Fact]
    public async Task Migrate_on_the_already_migrated_test_database_changes_nothing()
    {
        var (scope, db) = factory.CreateDbContext();
        using (scope)
        {
            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();

            Assert.Equal(0, await MigrateCommand.RunAsync(factory.Services));

            Assert.Equal(applied, (await db.Database.GetAppliedMigrationsAsync()).ToList());
        }
    }

    [Fact]
    public async Task Migrate_fails_with_exit_code_1_and_without_leaking_the_password_when_the_server_is_unreachable()
    {
        // Nothing listens on port 1, so the connection fails within a couple of seconds.
        using var site = FactoryFor("Server=127.0.0.1,1;Database=Nothing;User Id=sa;Password=Sup3r-Secret-Pw!;Connect Timeout=2;Encrypt=False");
        var originalError = Console.Error;
        var captured = new StringWriter();
        Console.SetError(captured);
        try
        {
            Assert.Equal(1, await MigrateCommand.RunAsync(site.Services));
        }
        finally
        {
            Console.SetError(originalError);
        }

        var message = captured.ToString();
        Assert.Contains("Migration failed", message);
        Assert.DoesNotContain("Sup3r-Secret-Pw!", message);
    }

    private static async Task DropThrowawayDatabaseAsync(WebApplicationFactory<Program> site)
    {
        using var scope = site.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        // Safety check before dropping anything: only ever drop this one throw-away database.
        if (db.Database.GetDbConnection().Database != ThrowawayDatabase)
        {
            throw new InvalidOperationException("Refusing to drop a database that is not the throw-away migrate test database.");
        }
        await db.Database.EnsureDeletedAsync();
    }
}
