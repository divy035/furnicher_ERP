using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Furniture.Infrastructure.Identity;

/// <summary>Creates signed JWT access tokens and random refresh tokens.</summary>
public sealed class TokenService(IOptions<JwtSettings> options, TimeProvider clock)
{
    /// <summary>Claim names used inside the access token.</summary>
    public static class ClaimNames
    {
        public const string UserId = "sub";
        public const string UserName = "name";
        public const string FullName = "full_name";
        public const string Role = "role";
        /// <summary>Changes whenever the password, role or active status changes, which invalidates old tokens.</summary>
        public const string SecurityStamp = "sstamp";
    }

    public static SymmetricSecurityKey CreateSigningKey(string key) => new(Encoding.UTF8.GetBytes(key));

    public (string Token, DateTime ExpiresAtUtc) CreateAccessToken(ApplicationUser user, IEnumerable<string> roles)
    {
        var settings = options.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(settings.AccessTokenMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = settings.Issuer,
            Audience = settings.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            Claims = new Dictionary<string, object>
            {
                [ClaimNames.UserId] = user.Id.ToString(),
                [ClaimNames.UserName] = user.UserName ?? string.Empty,
                [ClaimNames.FullName] = user.FullName,
                [ClaimNames.SecurityStamp] = user.SecurityStamp ?? string.Empty,
                [ClaimNames.Role] = roles.ToArray(),
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString()
            },
            SigningCredentials = new SigningCredentials(CreateSigningKey(settings.SigningKey), SecurityAlgorithms.HmacSha256)
        };

        return (new JsonWebTokenHandler().CreateToken(descriptor), expires);
    }

    /// <summary>A 512-bit random value, URL-safe. Only its hash is stored.</summary>
    public static string CreateRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static string HashRefreshToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
