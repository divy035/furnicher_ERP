using Furniture.Application.Common;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Furniture.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Identity;

/// <summary>
/// User management for Admins. Users are never deleted (their id is on every record they
/// created) — they are deactivated. Any change to password, role or active status renews
/// the user's security stamp and revokes their refresh tokens, so old sessions stop working.
/// </summary>
public sealed class UserAdminService(
    UserManager<ApplicationUser> userManager,
    AppDbContext db,
    IAuditLogger audit,
    ICurrentUser currentUser,
    ITenantContext tenantContext,
    TimeProvider clock) : IUserAdminService
{
    public async Task<IReadOnlyList<UserResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var users = await userManager.Users.AsNoTracking()
            .OrderBy(u => u.FullName).ThenBy(u => u.UserName)
            .ToListAsync(cancellationToken);
        var roleByUser = await LoadRolesAsync(cancellationToken);
        return users.Select(u => ToResponse(u, roleByUser.GetValueOrDefault(u.Id, string.Empty))).ToList();
    }

    public async Task<UserResponse> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id);
        return await ToResponseAsync(user);
    }

    public async Task<UserResponse> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken)
    {
        var user = await CreateUserAsync(request, cancellationToken);
        return await ToResponseAsync(user);
    }

    public async Task<UserResponse> CreateInitialAdminAsync(CreateUserRequest request, CancellationToken cancellationToken)
    {
        if (request.Role != Roles.Admin)
        {
            throw new BusinessRuleException("The initial user must be an Admin.");
        }

        if ((await userManager.GetUsersInRoleAsync(Roles.Admin)).Count > 0)
        {
            throw new ConflictException(
                "An administrator already exists. Additional users must be created by an Admin from the app.");
        }

        var user = await CreateUserAsync(request, cancellationToken, auditAction: "User.InitialAdminCreated");
        return await ToResponseAsync(user);
    }

    public async Task<UserResponse> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id);
        var currentRole = await GetRoleAsync(user);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        user.FullName = request.FullName.Trim();
        user.Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        user.NormalizedEmail = user.Email?.ToUpperInvariant();
        IdentityErrors.ThrowIfFailed(await userManager.UpdateAsync(user), "user");

        if (currentRole != request.Role)
        {
            if (currentRole == Roles.Admin)
            {
                await EnsureAnotherActiveAdminExistsAsync(user.Id, "change the role of");
            }

            if (!string.IsNullOrEmpty(currentRole))
            {
                IdentityErrors.ThrowIfFailed(await userManager.RemoveFromRoleAsync(user, currentRole), "role");
            }
            IdentityErrors.ThrowIfFailed(await userManager.AddToRoleAsync(user, request.Role), "role");
            await SignOutEverywhereAsync(user, "Role changed", cancellationToken);
            audit.Add("User.RoleChanged", "User", user.Id.ToString(), $"Role changed from '{currentRole}' to '{request.Role}'.");
        }

        audit.Add("User.Updated", "User", user.Id.ToString(), "Name/email updated.");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await ToResponseAsync(user);
    }

    public async Task<UserResponse> DeactivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id);

        if (user.Id == currentUser.UserId)
        {
            throw new BusinessRuleException("You cannot deactivate your own account.");
        }

        if (!user.IsActive)
        {
            return await ToResponseAsync(user);
        }

        if (await GetRoleAsync(user) == Roles.Admin)
        {
            await EnsureAnotherActiveAdminExistsAsync(user.Id, "deactivate");
        }

        user.IsActive = false;
        IdentityErrors.ThrowIfFailed(await userManager.UpdateAsync(user), "user");
        await SignOutEverywhereAsync(user, "User deactivated", cancellationToken);
        await audit.LogAsync("User.Deactivated", "User", user.Id.ToString(), cancellationToken: cancellationToken);

        return await ToResponseAsync(user);
    }

    public async Task<UserResponse> ActivateAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id);
        if (user.IsActive)
        {
            return await ToResponseAsync(user);
        }

        user.IsActive = true;
        IdentityErrors.ThrowIfFailed(await userManager.UpdateAsync(user), "user");
        await audit.LogAsync("User.Activated", "User", user.Id.ToString(), cancellationToken: cancellationToken);

        return await ToResponseAsync(user);
    }

    public async Task ResetPasswordAsync(Guid id, ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        var user = await FindAsync(id);

        // Validate BEFORE changing anything, so a weak password can't leave the user without one.
        var errors = new List<IdentityError>();
        foreach (var validator in userManager.PasswordValidators)
        {
            var check = await validator.ValidateAsync(userManager, user, request.NewPassword);
            errors.AddRange(check.Errors);
        }
        IdentityErrors.ThrowIfFailed(errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed([.. errors]), "newPassword");

        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, request.NewPassword);
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        IdentityErrors.ThrowIfFailed(await userManager.UpdateAsync(user), "user");
        await SignOutEverywhereAsync(user, "Password reset by admin", cancellationToken);
        await audit.LogAsync("User.PasswordReset", "User", user.Id.ToString(), "Password reset by an administrator.",
            cancellationToken: cancellationToken);
    }

    // ---------- helpers ----------

    private async Task<ApplicationUser> CreateUserAsync(CreateUserRequest request, CancellationToken cancellationToken,
        string auditAction = "User.Created")
    {
        // A user always belongs to the business of the Admin creating them (never chosen by the client).
        var tenantId = tenantContext.TenantId
            ?? throw new BusinessRuleException("Users can only be created inside a business.");
        var user = new ApplicationUser
        {
            TenantId = tenantId,
            UserName = request.UserName.Trim(),
            FullName = request.FullName.Trim(),
            Email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(),
            IsActive = true,
            LockoutEnabled = true,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };

        // User + role are saved together: either both succeed or neither does.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        IdentityErrors.ThrowIfFailed(await userManager.CreateAsync(user, request.Password));
        IdentityErrors.ThrowIfFailed(await userManager.AddToRoleAsync(user, request.Role), "role");
        audit.Add(auditAction, "User", user.Id.ToString(), $"User '{user.UserName}' created with role '{request.Role}'.");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return user;
    }

    private async Task SignOutEverywhereAsync(ApplicationUser user, string reason, CancellationToken cancellationToken)
    {
        IdentityErrors.ThrowIfFailed(await userManager.UpdateSecurityStampAsync(user), "user");
        await AuthService.RevokeAllForUserAsync(db, user.Id, reason, clock, cancellationToken);
    }

    private async Task EnsureAnotherActiveAdminExistsAsync(Guid userId, string verb)
    {
        var admins = await userManager.GetUsersInRoleAsync(Roles.Admin);
        if (!admins.Any(a => a.Id != userId && a.IsActive))
        {
            throw new BusinessRuleException(
                $"You cannot {verb} the last active Admin. Create or activate another Admin first.");
        }
    }

    private async Task<ApplicationUser> FindAsync(Guid id) =>
        await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("User not found.");

    private async Task<string> GetRoleAsync(ApplicationUser user) =>
        (await userManager.GetRolesAsync(user)).FirstOrDefault() ?? string.Empty;

    private async Task<Dictionary<Guid, string>> LoadRolesAsync(CancellationToken cancellationToken)
    {
        var pairs = await (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           select new { ur.UserId, r.Name })
            .ToListAsync(cancellationToken);
        return pairs.GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Name).FirstOrDefault() ?? string.Empty);
    }

    private async Task<UserResponse> ToResponseAsync(ApplicationUser user) =>
        ToResponse(user, await GetRoleAsync(user));

    private UserResponse ToResponse(ApplicationUser user, string role) => new(
        user.Id,
        user.UserName ?? string.Empty,
        user.FullName,
        user.Email,
        role,
        user.IsActive,
        user.LockoutEnd.HasValue && user.LockoutEnd.Value > clock.GetUtcNow(),
        user.CreatedAtUtc);
}
