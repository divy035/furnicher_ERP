using Furniture.Api.Extensions;
using Furniture.Api.Hosting;
using Furniture.Api.Middleware;
using Furniture.Api.Services;
using Furniture.Api.Setup;
using Furniture.Application;
using Furniture.Application.Interfaces;
using Furniture.Infrastructure;
using Furniture.Infrastructure.Data;

// ---------------------------------------------------------------------------
// 1) BUILD: register services in the dependency-injection (DI) container.
//    DI means classes ask for what they need in their constructor, and
//    ASP.NET Core creates and supplies those objects automatically.
// ---------------------------------------------------------------------------
var builder = WebApplication.CreateBuilder(args);

// Logging: ASP.NET Core's built-in logger (console + debug output).
// Log levels are controlled in appsettings*.json under "Logging".
// Request bodies, passwords and tokens are never logged.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Logging.AddDebug();

// Web server limits. A request body can be at most 1 MB (every request here is a small JSON form),
// so nobody can tie up the server with a huge upload. The "Server: Kestrel" header is hidden too.
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 1 * 1024 * 1024;
    options.AddServerHeader = false;
});

builder.Services.AddApplication();                         // business layer: validators
builder.Services.AddInfrastructure(builder.Configuration); // database + Identity layer
builder.Services.AddApiServices();                         // web layer: controllers, Swagger, errors, health
builder.Services.AddApiSecurity();                         // JWT login, roles/policies, rate limiting
builder.Services.AddReverseProxySupport();                 // optional (off by default): real client IP behind a proxy

// Daily housekeeping: remove refresh-token rows that expired more than 30 days ago
// (can be switched off with Maintenance:RefreshTokenCleanup=false).
builder.Services.AddHostedService<RefreshTokenCleanupService>();

// "Who is making this request?" — used to stamp CreatedBy/UpdatedBy and audit logs.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpContextCurrentUser>();

var app = builder.Build();

// One-time command-line commands: they do their job, then exit (no web server starts).
if (args.Length > 0 && args[0] == CreateAdminCommand.Name)
{
    Environment.ExitCode = await CreateAdminCommand.RunAsync(app.Services, args);
    return;
}
if (args.Length > 0 && args[0] == CreateAdminCommand.SuperAdminName)
{
    Environment.ExitCode = await CreateAdminCommand.RunSuperAdminAsync(app.Services, args);
    return;
}
if (args.Length > 0 && args[0] == ResetPasswordCommand.Name)
{
    Environment.ExitCode = await ResetPasswordCommand.RunAsync(app.Services, args);
    return;
}
if (args.Length > 0 && args[0] == MigrateCommand.Name)
{
    Environment.ExitCode = await MigrateCommand.RunAsync(app.Services);
    return;
}

// Production safety check: refuse to start with unsafe or unfinished settings (see the class for the list).
var configurationCheck = ProductionConfigurationValidator.Validate(app.Configuration, app.Environment);
foreach (var warning in configurationCheck.Warnings)
{
    app.Logger.LogWarning("Configuration warning: {Warning}", warning);
}
if (configurationCheck.Errors.Count > 0)
{
    Console.Error.WriteLine("The server was NOT started because the production settings are not safe/complete:");
    foreach (var error in configurationCheck.Errors)
    {
        Console.Error.WriteLine($"  - {error}");
    }
    Environment.ExitCode = 1;
    return;
}

// Development-only sample data (never runs in production). Controlled by "Seed:DevelopmentData".
if (app.Environment.IsDevelopment() && app.Configuration.GetValue("Seed:DevelopmentData", false))
{
    try
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DevelopmentDataSeeder>().SeedAsync();
    }
    catch (Exception ex)
    {
        // The API still starts; /api/v1/health will report the database problem.
        app.Logger.LogWarning(ex, "Development seed could not run. Is LocalDB available and the database migrated?");
    }
}

// ---------------------------------------------------------------------------
// 2) PIPELINE: every HTTP request passes through these steps, in order.
// ---------------------------------------------------------------------------

// Behind a trusted reverse proxy only (off by default): use the real client IP and "https" it reports.
if (ReverseProxySupport.IsEnabled(app.Configuration))
{
    app.UseForwardedHeaders();
}

// Protective headers (nosniff, no framing, no caching of /api data) on every response, errors included.
app.UseMiddleware<SecurityHeadersMiddleware>();
// Turns unhandled exceptions into safe responses (see Middleware/GlobalExceptionHandler.cs).
app.UseExceptionHandler();
// Gives empty 401/403/404 etc. responses a standard problem-details body.
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    // Swagger UI is only available while developing, never in production.
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Furniture Business API v1");
        options.DocumentTitle = "Furniture Business API";
    });
}
else
{
    // HSTS tells browsers to always use HTTPS for this site.
    app.UseHsts();
}

app.UseHttpsRedirection();

// Production: the API also serves the built web app from wwwroot (one site, one address).
if (FrontendHosting.IsAvailable(app.Environment))
{
    app.Logger.LogInformation("Serving the web app from {WebRoot}", app.Environment.WebRootPath);
    app.UseFrontend();
}

app.UseRateLimiter();     // reject floods early (login: per-IP limit)
app.UseAuthentication();  // who is calling? (reads and validates the JWT)
app.UseAuthorization();   // are they allowed? (roles/policies; login required by default)

app.MapControllers();

app.Run();

// Makes the auto-generated Program class visible to the test project
// (WebApplicationFactory<Program> starts the API in memory for tests).
public partial class Program;
