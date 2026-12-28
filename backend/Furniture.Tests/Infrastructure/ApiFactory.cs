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
                // The daily housekeeping job must not delete rows that tests create on purpose (it has its own test).
                ["Maintenance:RefreshTokenCleanup"] = "false",
                // A throw-away key that exists only for the test run.
                ["Jwt:SigningKey"] = "test-only-signing-key-" + Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                // High limits so normal tests are never throttled; the rate-limit test lowers them.
                ["RateLimiting:LoginPermitLimit"] = "1000",
                ["RateLimiting:SensitivePermitLimit"] = "1000",
                // appsettings.Development.json switches lockout OFF for the developer; the tests check the real rule.
                ["AccountLockout:Enabled"] = "true",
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

        // The business every test works in (created exactly like the app creates tenants).
        var tenant = TenantSetup.AddTenant(db, TestTenantCode, "Test Furniture Business");
        await db.SaveChangesAsync();
        TestTenantId = tenant.Id;
    }

    /// <summary>Business code of the tenant all tests use (unless a test makes its own).</summary>
    public const string TestTenantCode = "test";
    public Guid TestTenantId { get; private set; }

    /// <summary>
    /// A fresh DbContext (its own scope) for arranging/inspecting data in tests. It works inside
    /// the test tenant (or the given one), exactly like a request of a logged-in user of that business.
    /// </summary>
    public (IServiceScope Scope, AppDbContext Db) CreateDbContext(Guid? tenantId = null)
    {
        var scope = CreateTenantScope(tenantId);
        return (scope, scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>A DI scope that works inside the test tenant (or the given one), like a logged-in request.</summary>
    public IServiceScope CreateTenantScope(Guid? tenantId = null, string? tenantCode = null)
    {
        var scope = Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<Furniture.Application.Interfaces.ITenantContext>()
            .Set(tenantId ?? TestTenantId, tenantCode ?? TestTenantCode);
        return scope;
    }

    private TestUser? superAdmin;

    /// <summary>The platform Super Admin (no business). Only one can exist, so it is created once per test run.</summary>
    public async Task<TestUser> GetSuperAdminAsync()
    {
        if (superAdmin is null)
        {
            using var scope = Services.CreateScope(); // no tenant: the Super Admin belongs to no business
            var tenants = scope.ServiceProvider.GetRequiredService<Furniture.Application.Interfaces.ITenantAdminService>();
            var created = await tenants.CreateInitialSuperAdminAsync("platform-owner", "Platform Owner",
                AuthTestHelpers.DefaultPassword, CancellationToken.None);
            superAdmin = new TestUser(created.Id, created.UserName, AuthTestHelpers.DefaultPassword,
                Furniture.Application.Common.Roles.SuperAdmin, TenantCode: null);
        }
        return superAdmin;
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
