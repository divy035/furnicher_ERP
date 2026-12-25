using System.Security.Claims;
using System.Threading.RateLimiting;
using Furniture.Application.Common;
using Furniture.Infrastructure.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Furniture.Api.Extensions;

/// <summary>Settings for the refresh-token cookie ("AuthCookie" section).</summary>
public sealed class AuthCookieSettings
{
    public const string SectionName = "AuthCookie";
    public string Name { get; set; } = "fb_refresh";
    /// <summary>The cookie is only sent to the auth endpoints, never to other API calls.</summary>
    public string Path { get; set; } = "/api/v1/auth";
}

/// <summary>Rate limits ("RateLimiting" section). Counted per client IP address.</summary>
public sealed class RateLimitSettings
{
    public const string SectionName = "RateLimiting";
    public const string LoginPolicy = "login";
    public const string SensitivePolicy = "sensitive";

    public int LoginPermitLimit { get; set; } = 10;
    public int LoginWindowSeconds { get; set; } = 60;
    public int SensitivePermitLimit { get; set; } = 30;
    public int SensitiveWindowSeconds { get; set; } = 60;
}

/// <summary>
/// Authentication (who are you?), authorization (what may you do?) and rate limiting.
/// Values are read from configuration when first needed, and checked at startup.
/// </summary>
public static class SecurityExtensions
{
    public static IServiceCollection AddApiSecurity(this IServiceCollection services)
    {
        services.AddOptions<JwtSettings>()
            .BindConfiguration(JwtSettings.SectionName)
            .Validate(s => s.HasValidSigningKey,
                $"Jwt:SigningKey is missing or shorter than {JwtSettings.MinimumSigningKeyLength} characters. " +
                "Set it with 'dotnet user-secrets set \"Jwt:SigningKey\" \"<long random value>\"' (see docs/SETUP.md).")
            .Validate(s => s.AccessTokenMinutes is > 0 and <= 60, "Jwt:AccessTokenMinutes must be 1-60.")
            .Validate(s => s.RefreshTokenDays is > 0 and <= 30, "Jwt:RefreshTokenDays must be 1-30.")
            .ValidateOnStart();
        services.AddOptions<AuthCookieSettings>().BindConfiguration(AuthCookieSettings.SectionName);
        services.AddOptions<RateLimitSettings>().BindConfiguration(RateLimitSettings.SectionName);

        // ---- Authentication: validate the "Authorization: Bearer <token>" header ----
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtSettings>>((options, jwt) =>
            {
                var settings = jwt.Value;
                options.MapInboundClaims = false; // keep short claim names ("sub", "role")
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = settings.Issuer,
                    ValidateAudience = true,
                    ValidAudience = settings.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = TokenService.CreateSigningKey(settings.SigningKey),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = TokenService.ClaimNames.UserName,
                    RoleClaimType = TokenService.ClaimNames.Role
                };
                options.Events = new JwtBearerEvents { OnTokenValidated = EnsureUserStillValidAsync };
            });

        // ---- Authorization: secure by default ----
        services.AddAuthorization(options =>
        {
            var staffOrAdmin = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Admin, Roles.Staff)
                .Build();

            options.AddPolicy(Policies.StaffOrAdmin, staffOrAdmin);
            options.AddPolicy(Policies.AdminOnly, policy => policy
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Admin));
            options.AddPolicy(Policies.SuperAdminOnly, policy => policy
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireRole(Roles.SuperAdmin));
            options.AddPolicy(Policies.AnyUser, policy => policy
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireRole(Roles.Admin, Roles.Staff, Roles.SuperAdmin));

            // [Authorize] with no policy = StaffOrAdmin.
            options.DefaultPolicy = staffOrAdmin;
            // Endpoints WITHOUT any [Authorize]/[AllowAnonymous] also require login.
            // Forgetting an attribute can therefore never expose data.
            options.FallbackPolicy = staffOrAdmin;
        });

        // ---- Rate limiting: slows down password guessing ----
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, cancellationToken) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "60";
                await context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>()
                    .WriteAsync(new ProblemDetailsContext
                    {
                        HttpContext = context.HttpContext,
                        ProblemDetails = new ProblemDetails
                        {
                            Status = StatusCodes.Status429TooManyRequests,
                            Title = "Too many requests",
                            Detail = "Too many attempts. Please wait a minute and try again."
                        }
                    });
            };

            options.AddPolicy(RateLimitSettings.LoginPolicy, httpContext =>
            {
                var s = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitSettings>>().Value;
                return FixedWindowPerIp(httpContext, "login", s.LoginPermitLimit, s.LoginWindowSeconds);
            });
            options.AddPolicy(RateLimitSettings.SensitivePolicy, httpContext =>
            {
                var s = httpContext.RequestServices.GetRequiredService<IOptions<RateLimitSettings>>().Value;
                return FixedWindowPerIp(httpContext, "sensitive", s.SensitivePermitLimit, s.SensitiveWindowSeconds);
            });
        });

        return services;
    }

    private static RateLimitPartition<string> FixedWindowPerIp(HttpContext httpContext, string name, int limit, int windowSeconds)
    {
        // NOTE: behind a reverse proxy, switch on ForwardedHeaders (Hosting/ReverseProxySupport.cs,
        // docs/DEPLOYMENT.md) so this is the real client IP, not the proxy's.
        var ip = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter($"{name}:{ip}", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = TimeSpan.FromSeconds(windowSeconds),
            QueueLimit = 0
        });
    }

    /// <summary>
    /// Runs for every request with a valid token. Rejects the token if the user was
    /// deactivated, or their password/role changed after the token was issued
    /// (detected by a changed security stamp). This makes "sign out everywhere" immediate.
    /// </summary>
    private static async Task EnsureUserStillValidAsync(TokenValidatedContext context)
    {
        var userId = context.Principal?.FindFirstValue(TokenService.ClaimNames.UserId);
        var stamp = context.Principal?.FindFirstValue(TokenService.ClaimNames.SecurityStamp);
        var tenantClaim = context.Principal?.FindFirstValue(TokenService.ClaimNames.TenantId);
        var services = context.HttpContext.RequestServices;
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        // MULTI-TENANCY: the request works in the business written in the (signed) token.
        // The business must still exist and be active; then the user is looked up inside it,
        // so a token can never be used against another business's data.
        if (tenantClaim is not null)
        {
            var db = services.GetRequiredService<Furniture.Infrastructure.Data.AppDbContext>();
            var tenant = Guid.TryParse(tenantClaim, out var tenantId)
                ? await db.Tenants.AsNoTracking().Where(t => t.Id == tenantId)
                    .Select(t => new { t.Id, t.Code, t.IsActive }).SingleOrDefaultAsync()
                : null;
            if (tenant is null || !tenant.IsActive)
            {
                context.Fail("This business is not active. Please contact the administrator.");
                return;
            }
            services.GetRequiredService<Furniture.Application.Interfaces.ITenantContext>().Set(tenant.Id, tenant.Code);
        }

        var user = userId is null ? null : await userManager.FindByIdAsync(userId);
        if (user is null || !user.IsActive || !string.Equals(user.SecurityStamp, stamp, StringComparison.Ordinal))
        {
            context.Fail("This session is no longer valid. Please log in again.");
        }
    }
}
