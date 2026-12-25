namespace Furniture.Api.Hosting;

/// <summary>
/// Refuses to start a Production server with unsafe or unfinished settings, with a plain message
/// that says exactly what to fix. (The Jwt signing key and the connection-string placeholder are
/// checked separately, at startup, by their own validation.)
/// Development is never blocked.
/// </summary>
internal static class ProductionConfigurationValidator
{
    public sealed record Result(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

    public static Result Validate(IConfiguration configuration, IHostEnvironment environment)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        if (environment.IsDevelopment())
        {
            return new Result(errors, warnings);
        }

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString) ||
            connectionString.StartsWith("SET_", StringComparison.Ordinal))
        {
            errors.Add("ConnectionStrings__DefaultConnection is not set. Set it as an environment variable on the server.");
        }
        else if (connectionString.Contains("(localdb)", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("The database is SQL Server LocalDB. That is meant for developing; use SQL Server Express/Standard on a real server.");
        }

        if (configuration.GetValue("Seed:DevelopmentData", false))
        {
            errors.Add("Seed__DevelopmentData is true. Sample data must never be switched on in production. Remove that setting.");
        }

        var allowedHosts = configuration["AllowedHosts"];
        if (string.IsNullOrWhiteSpace(allowedHosts) || allowedHosts.Split(';').Any(h => h.Trim() == "*"))
        {
            errors.Add("AllowedHosts is '*' (any website name is accepted). Set the environment variable " +
                       "AllowedHosts to your real website name, e.g. AllowedHosts=khata.example.com (several names separated by ';').");
        }

        var defaultLogLevel = configuration["Logging:LogLevel:Default"];
        if (string.Equals(defaultLogLevel, "Debug", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(defaultLogLevel, "Trace", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add($"Logging:LogLevel:Default is '{defaultLogLevel}'. That writes very detailed logs; use Information or Warning in production.");
        }

        return new Result(errors, warnings);
    }
}
