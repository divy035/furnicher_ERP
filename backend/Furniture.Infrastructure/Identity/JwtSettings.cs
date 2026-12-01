namespace Furniture.Infrastructure.Identity;

/// <summary>
/// Settings from the "Jwt" section of configuration.
/// SigningKey is a SECRET: set it with "dotnet user-secrets" locally and an
/// environment variable (Jwt__SigningKey) in production. Never put it in appsettings.json.
/// </summary>
public sealed class JwtSettings
{
    public const string SectionName = "Jwt";
    public const int MinimumSigningKeyLength = 32;

    public string Issuer { get; set; } = "FurnitureBusiness.Api";
    public string Audience { get; set; } = "FurnitureBusiness.Client";
    public string SigningKey { get; set; } = string.Empty;
    /// <summary>Short-lived: a stolen access token is useful for minutes only.</summary>
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;

    public bool HasValidSigningKey =>
        SigningKey.Length >= MinimumSigningKeyLength && !SigningKey.StartsWith("SET_", StringComparison.Ordinal);
}
