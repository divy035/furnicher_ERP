using System.Collections.Concurrent;
using Furniture.Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Furniture.Tests.Infrastructure;

/// <summary>
/// Starts the real API in memory, pointed at a DEDICATED test database
/// (FurnitureBusiness_Test) — never the development database.
/// The test database is dropped and rebuilt from the migrations once per test run,
/// which also proves that the migrations apply cleanly to an empty database.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestDatabaseName = "FurnitureBusiness_Test";

    private const string TestConnectionString =
        $"Server=(localdb)\\MSSQLLocalDB;Database={TestDatabaseName};Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True";

    /// <summary>Every log message the API writes during the tests (to prove no secrets are logged).</summary>
    public CapturingLoggerProvider LogCapture { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = TestConnectionString,
                ["Seed:DevelopmentData"] = "false",
                // A throw-away key that exists only for the test run.
                ["Jwt:SigningKey"] = "test-only-signing-key-" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                // High limits so normal tests are never throttled; the rate-limit test lowers them.
                ["RateLimiting:LoginPermitLimit"] = "1000",
                ["RateLimiting:SensitivePermitLimit"] = "1000",
                // Many tests deliberately insert invalid rows; hide EF's expected error logs.
                ["Logging:LogLevel:Microsoft.EntityFrameworkCore"] = "None",
                ["Logging:LogLevel:Microsoft.AspNetCore.HttpsPolicy"] = "None"
            }));
        builder.ConfigureLogging(logging => logging.AddProvider(LogCapture));
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Safety check before dropping anything: only ever drop the test database.
        if (db.Database.GetDbConnection().Database != TestDatabaseName)
        {
            throw new InvalidOperationException("Refusing to reset a database that is not the test database.");
        }

        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }

    /// <summary>A fresh DbContext (its own scope) for arranging/inspecting data in tests.</summary>
    public (IServiceScope Scope, AppDbContext Db) CreateDbContext()
    {
        var scope = Services.CreateScope();
        return (scope, scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    Task IAsyncLifetime.DisposeAsync() => base.DisposeAsync().AsTask();
}

/// <summary>All tests that use the database share one ApiFactory and run one after another.</summary>
[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<ApiFactory>
{
    public const string Name = "Database";
}

/// <summary>Collects every formatted log message (including exception text).</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(this, categoryName);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(CapturingLoggerProvider provider, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            provider.Messages.Enqueue($"{category}: {formatter(state, exception)} {exception}");
    }
}
