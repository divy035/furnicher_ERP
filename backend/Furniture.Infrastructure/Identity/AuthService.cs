using Furniture.Application.Common;
using Furniture.Application.DTOs.Auth;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Domain.Entities;
using Furniture.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Furniture.Infrastructure.Identity;

/// <summary>
/// Login, token refresh (with rotation and reuse detection), logout and password change.
/// Passwords are checked by ASP.NET Core Identity against a salted PBKDF2 hash.
/// </summary>
public sealed class AuthService(
    UserManager<ApplicationUser> userManager,
    AppDbContext db,
    TokenService tokenService,
    IAuditLogger audit,
    ICurrentUser currentUser,
    ITenantContext tenantContext,
    IOptions<JwtSettings> jwtOptions,
    IOptions<AccountLockoutSettings> lockoutOptions,
    TimeProvider clock,
    ILogger<AuthService> logger) : IAuthService
{
    private bool LockoutEnabled => lockoutOptions.Value.Enabled;

    // Used to spend the same time on unknown user names as on real ones,
    // so response timing doesn't reveal which user names exist.
    private static readonly Lazy<string> DummyPasswordHash = new(() =>
        new PasswordHasher<ApplicationUser>().HashPassword(new ApplicationUser(), Guid.NewGuid().ToString()));

    public async Task<AuthSession?> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        // 1) Which business? An empty code means a Super Admin (platform) login.
        //    An unknown or deactivated business gets exactly the same answer and timing as a wrong password.
        Tenant? tenant = null;
        var code = TenantRules.NormalizeCode(request.TenantCode);
        if (code.Length > 0)
        {
            tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Code == code, cancellationToken);
            if (tenant is null || !tenant.IsActive)
            {
                userManager.PasswordHasher.VerifyHashedPassword(new ApplicationUser(), DummyPasswordHash.Value, request.Password);
                await audit.LogAsync("Auth.LoginFailed",
                    details: tenant is null ? "Unknown business code." : $"Business '{tenant.Code}' is deactivated.",
                    cancellationToken: cancellationToken);
                return null;
            }
        }

        // 2) From here on, every look-up (user name, roles) happens inside that business only.
        tenantContext.Set(tenant?.Id, tenant?.Code);

        var user = await userManager.FindByNameAsync(request.UserName.Trim());

        // Without a business code only a Super Admin can log in.
        if (user is not null && tenant is null && !await userManager.IsInRoleAsync(user, Roles.SuperAdmin))
        {
            user = null;
        }

        if (user is null)
        {
            userManager.PasswordHasher.VerifyHashedPassword(new ApplicationUser(), DummyPasswordHash.Value, request.Password);
            // The attempted name is NOT stored: people sometimes type their password into the user name box.
            await audit.LogAsync("Auth.LoginFailed", details: "Unknown user name.", cancellationToken: cancellationToken);
            return null;
        }

        // Account lockout can be switched off (AccountLockout:Enabled = false, e.g. in Development).
        if (LockoutEnabled && await userManager.IsLockedOutAsync(user))
        {
            await audit.LogAsync("Auth.LoginBlocked", "User", user.Id.ToString(), "Account is temporarily locked.",
                user.Id, user.UserName, cancellationToken);
            return null;
        }

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            var lockedNow = false;
            if (LockoutEnabled)
            {
                await userManager.AccessFailedAsync(user); // counts towards lockout
                lockedNow = await userManager.IsLockedOutAsync(user);
            }
            await audit.LogAsync(lockedNow ? "Auth.LockedOut" : "Auth.LoginFailed", "User", user.Id.ToString(),
                lockedNow ? "Too many wrong passwords; account locked." : "Wrong password.",
                user.Id, user.UserName, cancellationToken);
            return null;
        }

        if (!user.IsActive)
        {
            await audit.LogAsync("Auth.LoginFailed", "User", user.Id.ToString(), "Account is deactivated.",
                user.Id, user.UserName, cancellationToken);
            return null;
        }

        await userManager.ResetAccessFailedCountAsync(user);

        var session = await CreateSessionAsync(user, familyId: Guid.NewGuid(), cancellationToken);
        audit.Add("Auth.LoginSucceeded", "User", user.Id.ToString(), userId: user.Id, userName: user.UserName);
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("User {UserId} logged in.", user.Id);
        return session.Session;
    }

    public async Task<AuthSession?> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        var hash = TokenService.HashRefreshToken(refreshToken);
        var now = clock.GetUtcNow().UtcDateTime;

        var stored = await db.RefreshTokens.AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (stored is null)
        {
            return null;
        }

        if (stored.RevokedAtUtc is not null)
        {
            await HandleReuseAsync(stored, cancellationToken);
            return null;
        }

        if (stored.ExpiresAtUtc <= now)
        {
            return null;
        }

        // Work inside the user's business (the refresh cookie itself carries no tenant).
        var owner = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == stored.UserId)
            .Select(u => new { u.TenantId })
            .SingleOrDefaultAsync(cancellationToken);
        Tenant? tenant = null;
        if (owner?.TenantId is { } tenantId)
        {
            tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == tenantId, cancellationToken);
            if (tenant is null || !tenant.IsActive)
            {
                await RevokeFamilyAsync(stored.FamilyId, "Business deactivated", cancellationToken);
                return null;
            }
        }
        tenantContext.Set(tenant?.Id, tenant?.Code);

        var user = await userManager.FindByIdAsync(stored.UserId.ToString());
        if (user is null || !user.IsActive)
        {
            await RevokeFamilyAsync(stored.FamilyId, "User inactive", cancellationToken);
            return null;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var newTokenId = Guid.NewGuid();
        // Atomic "claim": only succeeds if nobody else used this token a moment ago.
        var claimed = await db.RefreshTokens
            .Where(t => t.Id == stored.Id && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAtUtc, now)
                .SetProperty(t => t.RevokedReason, "Rotated")
                .SetProperty(t => t.ReplacedByTokenId, newTokenId), cancellationToken);

        if (claimed == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            await HandleReuseAsync(stored, cancellationToken);
            return null;
        }

        var session = await CreateSessionAsync(user, stored.FamilyId, cancellationToken, newTokenId);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return session.Session;
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(refreshToken))
        {
            return;
        }

        var hash = TokenService.HashRefreshToken(refreshToken);
        var stored = await db.RefreshTokens.AsNoTracking()
            .SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (stored is null)
        {
            return;
        }

        await RevokeFamilyAsync(stored.FamilyId, "Logout", cancellationToken);
        await audit.LogAsync("Auth.Logout", "User", stored.UserId.ToString(), userId: stored.UserId,
            cancellationToken: cancellationToken);
    }

    public async Task<UserSummary> GetCurrentUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw new NotFoundException("User not found.");
        var roles = await userManager.GetRolesAsync(user);
        return new UserSummary(user.Id, user.UserName ?? string.Empty, user.FullName, roles.ToList(),
            await TenantSummaryAsync(user, cancellationToken));
    }

    private async Task<TenantSummary?> TenantSummaryAsync(ApplicationUser user, CancellationToken cancellationToken) =>
        user.TenantId is { } tenantId
            ? await db.Tenants.AsNoTracking().Where(t => t.Id == tenantId)
                .Select(t => new TenantSummary(t.Id, t.Code, t.Name, db.TenantLogos.Any(l => l.TenantId == t.Id)))
                .SingleOrDefaultAsync(cancellationToken)
            : null;

    public async Task ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw new NotFoundException("User not found.");

        var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (result.Errors.Any(e => e.Code == "PasswordMismatch"))
        {
            await audit.LogAsync("Auth.PasswordChangeFailed", "User", user.Id.ToString(), "Current password was wrong.",
                cancellationToken: cancellationToken);
            throw new RequestValidationException("currentPassword", "Current password is incorrect.");
        }
        IdentityErrors.ThrowIfFailed(result, "newPassword");

        // ChangePasswordAsync already changed the security stamp, so existing access tokens stop working.
        await RevokeAllForUserAsync(db, user.Id, "Password changed", clock, cancellationToken);
        await audit.LogAsync("Auth.PasswordChanged", "User", user.Id.ToString(), cancellationToken: cancellationToken);
    }

    /// <summary>Revokes every active refresh token of a user (used after password/role/status changes).</summary>
    internal static Task<int> RevokeAllForUserAsync(AppDbContext db, Guid userId, string reason, TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAtUtc, now)
                .SetProperty(t => t.RevokedReason, reason), cancellationToken);
    }

    private async Task<(AuthSession Session, RefreshToken Entity)> CreateSessionAsync(
        ApplicationUser user, Guid familyId, CancellationToken cancellationToken, Guid? tokenId = null)
    {
        var settings = jwtOptions.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var roles = await userManager.GetRolesAsync(user);
        var tenant = await TenantSummaryAsync(user, cancellationToken);
        var (accessToken, accessExpires) = tokenService.CreateAccessToken(user, roles, tenant?.Code);

        var rawRefreshToken = TokenService.CreateRefreshToken();
        var entity = new RefreshToken
        {
            Id = tokenId ?? Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = TokenService.HashRefreshToken(rawRefreshToken),
            FamilyId = familyId,
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddDays(settings.RefreshTokenDays),
            CreatedByIp = currentUser.IpAddress
        };
        db.RefreshTokens.Add(entity);

        var summary = new UserSummary(user.Id, user.UserName ?? string.Empty, user.FullName, roles.ToList(), tenant);
        return (new AuthSession(accessToken, accessExpires, rawRefreshToken, entity.ExpiresAtUtc, summary), entity);
    }

    private async Task HandleReuseAsync(RefreshToken stored, CancellationToken cancellationToken)
    {
        // A token that was already used/revoked came back: it may have been stolen.
        // Sign out every session from that login to be safe.
        await RevokeFamilyAsync(stored.FamilyId, "Reuse detected", cancellationToken);
        await audit.LogAsync("Auth.RefreshTokenReuseDetected", "User", stored.UserId.ToString(),
            "A revoked refresh token was presented; all sessions from that login were revoked.",
            stored.UserId, cancellationToken: cancellationToken);
        logger.LogWarning("Refresh token reuse detected for user {UserId}; token family revoked.", stored.UserId);
    }

    private Task<int> RevokeFamilyAsync(Guid familyId, string reason, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        return db.RefreshTokens
            .Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAtUtc, now)
                .SetProperty(t => t.RevokedReason, reason), cancellationToken);
    }
}
