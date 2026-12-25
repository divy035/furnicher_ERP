using Furniture.Application.Interfaces;
using Furniture.Infrastructure.Auditing;
using Furniture.Infrastructure.Data;
using Furniture.Infrastructure.Data.Interceptors;
using Furniture.Infrastructure.Identity;
using Furniture.Infrastructure.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Furniture.Infrastructure;

/// <summary>
/// One place to register everything the Infrastructure layer provides
/// (database context, Identity stores, repositories). Program.cs calls this once.
/// </summary>
public static class DependencyInjection
{
    public const string ConnectionStringName = "DefaultConnection";

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AuditingSaveChangesInterceptor>();
        // The current request's business (tenant); read by every database query.
        services.AddScoped<ITenantContext, TenantContext>();

        services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        {
            // Read the connection string when the DbContext is first needed, from the
            // final configuration (appsettings → user secrets → environment variables).
            var config = serviceProvider.GetRequiredService<IConfiguration>();
            var connectionString = config.GetConnectionString(ConnectionStringName);

            if (string.IsNullOrWhiteSpace(connectionString) ||
                connectionString.StartsWith("SET_", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Connection string '{ConnectionStringName}' is not configured. " +
                    $"Set it in appsettings.Development.json for local development, or with the " +
                    $"environment variable ConnectionStrings__{ConnectionStringName} in production.");
            }

            options.UseSqlServer(connectionString, sql =>
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName));
            options.AddInterceptors(serviceProvider.GetRequiredService<AuditingSaveChangesInterceptor>());
            // Every tenant table has the same filter, so a required navigation (e.g. Sale → Customer)
            // can never point into another tenant: EF's generic warning about this does not apply.
            options.ConfigureWarnings(w => w.Ignore(
                Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));
        });

        // /api/v1/health now also checks that the database can be reached.
        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");

        services.AddScoped<DevelopmentDataSeeder>();

        // ASP.NET Core Identity: users/roles stored by EF Core, PBKDF2 password hashing,
        // lockout after repeated wrong passwords. No cookie or public sign-up is configured.
        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.Password.RequiredLength = 10;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredUniqueChars = 4;

                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                options.Lockout.AllowedForNewUsers = true;

                options.User.RequireUniqueEmail = false; // staff may not have email
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();

        services.AddScoped<TokenService>();
        services.AddScoped<RefreshTokenCleanup>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserAdminService, UserAdminService>();
        services.AddScoped<ITenantAdminService, TenantAdminService>();
        services.AddScoped<IAuditLogger, AuditLogger>();

        // Business workflows (Phase 3+).
        services.AddScoped<DocumentNumberGenerator>();
        services.AddScoped<ICustomerService, CustomerService>();
        services.AddScoped<LedgerPoster>();
        services.AddScoped<ILedgerService, LedgerService>();
        services.AddScoped<StockPoster>();
        services.AddScoped<IItemService, ItemService>();
        services.AddScoped<IItemCategoryService, ItemCategoryService>();
        services.AddScoped<IStockService, StockService>();
        services.AddScoped<ISaleService, SaleService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<IReportService, ReportService>();
        services.AddScoped<IQuotationService, QuotationService>();
        services.AddScoped<IBusinessProfileService, BusinessProfileService>();

        return services;
    }
}
