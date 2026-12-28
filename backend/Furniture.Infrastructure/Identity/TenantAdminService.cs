using Furniture.Application.Common;
using Furniture.Application.DTOs.Tenants;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Domain.Entities;
using Furniture.Infrastructure.Data;
using Furniture.Infrastructure.Data.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Identity;

/// <summary>
/// Tenant (business) management for the Super Admin — full CRUD over the API:
/// create (with its settings, number counters and first Admin, in ONE transaction), read, update
/// (code, name, active, and the main Admin's user name / full name / password), soft delete and restore.
/// Delete never removes data: the tenant is switched off and hidden, and can be restored.
/// The Super Admin never sees any tenant's business data — only the tenant list.
/// </summary>
public sealed class TenantAdminService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    ITenantContext tenantContext,
    ICurrentUser currentUser,
    IAuditLogger audit,
    TimeProvider clock) : ITenantAdminService
{
    // ---------------------------------------------------------------- read

    public async Task<IReadOnlyList<TenantResponse>> ListAsync(bool includeDeleted, CancellationToken cancellationToken) =>
        // Sort the tenant rows first: EF cannot sort on a property of the final TenantResponse record.
        await Project(db.Tenants.AsNoTracking().Where(t => includeDeleted || t.DeletedAtUtc == null).OrderBy(t => t.Name))
            .ToListAsync(cancellationToken);

    public async Task<TenantResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await Project(db.Tenants.AsNoTracking().Where(t => t.Id == id)).SingleOrDefaultAsync(cancellationToken)
        ?? throw new NotFoundException("Business not found.");

    /// <summary>Tenant row + user count + its main Admin (the first Admin created), in one SQL query.</summary>
    private IQueryable<TenantResponse> Project(IQueryable<Tenant> tenants)
    {
        var users = db.Users.IgnoreQueryFilters();
        var admins = from u in users
                     join ur in db.UserRoles on u.Id equals ur.UserId
                     where ur.RoleId == RoleConfiguration.AdminRoleId
                     select u;
        return tenants.Select(t => new
            {
                Tenant = t,
                UserCount = users.Count(u => u.TenantId == t.Id),
                Admin = admins.Where(a => a.TenantId == t.Id).OrderBy(a => a.CreatedAtUtc).ThenBy(a => a.Id).FirstOrDefault()
            })
            .Select(x => new TenantResponse(x.Tenant.Id, x.Tenant.Code, x.Tenant.Name, x.Tenant.IsActive, x.UserCount,
                x.Tenant.CreatedAtUtc,
                x.Admin == null ? null : x.Admin.Id,
                x.Admin == null ? null : x.Admin.UserName,
                x.Admin == null ? null : x.Admin.FullName,
                x.Tenant.DeletedAtUtc,
                db.TenantLogos.Any(l => l.TenantId == x.Tenant.Id)));
    }

    // ---------------------------------------------------------------- logo

    public async Task<TenantResponse> SetLogoAsync(Guid id, byte[] data, CancellationToken cancellationToken)
    {
        var tenant = await FindTenantAsync(id, cancellationToken);
        var contentType = LogoRules.DetectContentType(data)
            ?? throw new RequestValidationException("file", LogoRules.Hint + " SVG files must not contain scripts or outside links.");

        var logo = await db.TenantLogos.SingleOrDefaultAsync(l => l.TenantId == id, cancellationToken);
        var replacing = logo is not null;
        if (logo is null)
        {
            logo = new TenantLogo { TenantId = id };
            db.TenantLogos.Add(logo);
        }
        logo.ContentType = contentType;
        logo.Data = data;
        logo.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime; // also for a new row (the interceptor stamps only updates)
        logo.UpdatedByUserId = currentUser.UserId;

        audit.Add(replacing ? "Tenant.LogoReplaced" : "Tenant.LogoAdded", "Tenant", id.ToString(),
            $"Logo of '{tenant.Name}' set ({contentType}, {data.Length / 1024.0:0.#} KB).");
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<TenantResponse> RemoveLogoAsync(Guid id, CancellationToken cancellationToken)
    {
        var tenant = await FindTenantAsync(id, cancellationToken);
        var logo = await db.TenantLogos.SingleOrDefaultAsync(l => l.TenantId == id, cancellationToken);
        if (logo is not null)
        {
            db.TenantLogos.Remove(logo);
            audit.Add("Tenant.LogoRemoved", "Tenant", id.ToString(), $"Logo of '{tenant.Name}' removed.");
            await db.SaveChangesAsync(cancellationToken);
        }
        return await GetAsync(id, cancellationToken);
    }

    public async Task<LogoFile?> GetLogoAsync(Guid id, CancellationToken cancellationToken) =>
        await db.TenantLogos.AsNoTracking()
            .Where(l => l.TenantId == id)
            .Select(l => new LogoFile(l.ContentType, l.Data, l.UpdatedAtUtc))
            .SingleOrDefaultAsync(cancellationToken);

    // ---------------------------------------------------------------- create

    public async Task<TenantResponse> CreateAsync(CreateTenantRequest request, CancellationToken cancellationToken)
    {
        var code = TenantRules.NormalizeCode(request.Code);
        var name = TextInput.CleanLine(request.Name)!;
        await EnsureCodeFreeAsync(code, null, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var tenant = TenantSetup.AddTenant(db, code, name);

        // Work "inside" the new tenant while creating its first Admin, so the user and the
        // user-name check belong to that business. Always switch back afterwards.
        await InsideTenantAsync(tenant, async () =>
        {
            await db.SaveChangesAsync(cancellationToken);

            var admin = new ApplicationUser
            {
                TenantId = tenant.Id,
                UserName = request.AdminUserName.Trim(),
                FullName = request.AdminFullName.Trim(),
                IsActive = true,
                LockoutEnabled = true,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime
            };
            IdentityErrors.ThrowIfFailed(await userManager.CreateAsync(admin, request.AdminPassword), "adminPassword");
            IdentityErrors.ThrowIfFailed(await userManager.AddToRoleAsync(admin, Roles.Admin), "role");
        });

        audit.Add("Tenant.Created", "Tenant", tenant.Id.ToString(),
            $"Business '{tenant.Name}' (code '{tenant.Code}') created with Admin '{request.AdminUserName.Trim()}'.");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetAsync(tenant.Id, cancellationToken);
    }

    // ---------------------------------------------------------------- update

    public async Task<TenantResponse> UpdateAsync(Guid id, UpdateTenantRequest request, CancellationToken cancellationToken)
    {
        var tenant = await FindTenantAsync(id, cancellationToken);
        if (tenant.IsDeleted)
        {
            throw new BusinessRuleException("This business is deleted. Restore it first (POST /api/v1/tenants/{id}/restore).");
        }
        var code = TenantRules.NormalizeCode(request.Code);
        await EnsureCodeFreeAsync(code, id, cancellationToken);

        var before = Describe(tenant);
        var deactivating = tenant.IsActive && !request.IsActive;
        var changes = new List<string>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        tenant.Code = code;
        tenant.Name = TextInput.CleanLine(request.Name)!;
        tenant.IsActive = request.IsActive;

        var newUserName = string.IsNullOrWhiteSpace(request.AdminUserName) ? null : request.AdminUserName.Trim();
        var newFullName = string.IsNullOrWhiteSpace(request.AdminFullName) ? null : request.AdminFullName.Trim();
        var newPassword = string.IsNullOrEmpty(request.AdminPassword) ? null : request.AdminPassword;

        if (newUserName is not null || newFullName is not null || newPassword is not null)
        {
            var adminId = (await GetAsync(id, cancellationToken)).AdminUserId
                ?? throw new BusinessRuleException("This business has no Admin user to change.");

            await InsideTenantAsync(tenant, async () =>
            {
                var admin = await userManager.FindByIdAsync(adminId.ToString())
                    ?? throw new NotFoundException("The business's Admin user was not found.");

                if (newUserName is not null && newUserName != admin.UserName)
                {
                    // Identity checks the name is free INSIDE this business (the user filter is on this tenant).
                    IdentityErrors.ThrowIfFailed(await userManager.SetUserNameAsync(admin, newUserName), "adminUserName");
                    changes.Add($"Admin user name '{newUserName}'");
                }
                if (newFullName is not null && newFullName != admin.FullName)
                {
                    admin.FullName = newFullName;
                    IdentityErrors.ThrowIfFailed(await userManager.UpdateAsync(admin), "adminFullName");
                    changes.Add("Admin full name");
                }
                if (newPassword is not null)
                {
                    await SetPasswordAsync(admin, newPassword, cancellationToken);
                    changes.Add("Admin password (Admin signed out everywhere)");
                }
            });
        }

        if (deactivating)
        {
            await SignOutAllUsersAsync(id, "Business deactivated", cancellationToken);
        }

        audit.Add("Tenant.Updated", "Tenant", id.ToString(),
            $"Before: {before}. After: {Describe(tenant)}." + (changes.Count > 0 ? " Also changed: " + string.Join(", ", changes) + "." : ""));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetAsync(id, cancellationToken);
    }

    // ---------------------------------------------------------------- delete (soft) and restore

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var tenant = await FindTenantAsync(id, cancellationToken);
        if (tenant.IsDeleted)
        {
            return; // deleting twice changes nothing
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        tenant.IsActive = false;
        tenant.DeletedAtUtc = clock.GetUtcNow().UtcDateTime;
        tenant.DeletedByUserId = currentUser.UserId;
        await SignOutAllUsersAsync(id, "Business deleted", cancellationToken);

        audit.Add("Tenant.Deleted", "Tenant", id.ToString(),
            $"Business '{tenant.Name}' (code '{tenant.Code}') deleted (soft delete: all data kept, can be restored).");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<TenantResponse> RestoreAsync(Guid id, CancellationToken cancellationToken)
    {
        var tenant = await FindTenantAsync(id, cancellationToken);
        if (tenant.IsDeleted)
        {
            tenant.DeletedAtUtc = null;
            tenant.DeletedByUserId = null;
            tenant.IsActive = true;
            audit.Add("Tenant.Restored", "Tenant", id.ToString(), $"Business '{tenant.Name}' (code '{tenant.Code}') restored.");
            await db.SaveChangesAsync(cancellationToken);
        }
        return await GetAsync(id, cancellationToken);
    }

    // ---------------------------------------------------------------- Super Admin setup

    public async Task<UserResponse> CreateInitialSuperAdminAsync(string userName, string fullName, string password,
        CancellationToken cancellationToken)
    {
        if (tenantContext.TenantId is not null)
        {
            throw new InvalidOperationException("A Super Admin does not belong to a business.");
        }
        if ((await userManager.GetUsersInRoleAsync(Roles.SuperAdmin)).Count > 0)
        {
            throw new ConflictException(
                "A Super Admin already exists. Only one first Super Admin can be created with this command.");
        }

        var user = new ApplicationUser
        {
            TenantId = null,
            UserName = userName.Trim(),
            FullName = fullName.Trim(),
            IsActive = true,
            LockoutEnabled = true,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        };

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        IdentityErrors.ThrowIfFailed(await userManager.CreateAsync(user, password), "password");
        IdentityErrors.ThrowIfFailed(await userManager.AddToRoleAsync(user, Roles.SuperAdmin), "role");
        audit.Add("User.InitialSuperAdminCreated", "User", user.Id.ToString(), $"Super Admin '{user.UserName}' created.");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new UserResponse(user.Id, user.UserName ?? string.Empty, user.FullName, user.Email, Roles.SuperAdmin,
            user.IsActive, false, user.CreatedAtUtc);
    }

    // ---------------------------------------------------------------- helpers

    private async Task<Tenant> FindTenantAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Tenants.SingleOrDefaultAsync(t => t.Id == id, cancellationToken)
        ?? throw new NotFoundException("Business not found.");

    private static string Describe(Tenant t) =>
        $"'{t.Name}' (code '{t.Code}', {(t.IsActive ? "active" : "inactive")})";

    /// <summary>Runs <paramref name="work"/> as if inside the tenant (user look-ups are scoped to it), then switches back.</summary>
    private async Task InsideTenantAsync(Tenant tenant, Func<Task> work)
    {
        var (previousId, previousCode) = (tenantContext.TenantId, tenantContext.TenantCode);
        tenantContext.Set(tenant.Id, tenant.Code);
        try
        {
            await work();
        }
        finally
        {
            tenantContext.Set(previousId, previousCode);
        }
    }

    /// <summary>Same rules as the Admin's password reset: policy check first, then hash, unlock, sign out everywhere.</summary>
    private async Task SetPasswordAsync(ApplicationUser user, string password, CancellationToken cancellationToken)
    {
        var errors = new List<IdentityError>();
        foreach (var validator in userManager.PasswordValidators)
        {
            errors.AddRange((await validator.ValidateAsync(userManager, user, password)).Errors);
        }
        IdentityErrors.ThrowIfFailed(errors.Count == 0 ? IdentityResult.Success : IdentityResult.Failed([.. errors]), "adminPassword");

        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, password);
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        IdentityErrors.ThrowIfFailed(await userManager.UpdateAsync(user), "adminPassword");
        IdentityErrors.ThrowIfFailed(await userManager.UpdateSecurityStampAsync(user), "adminPassword");
        await AuthService.RevokeAllForUserAsync(db, user.Id, "Password changed by Super Admin", clock, cancellationToken);
    }

    /// <summary>
    /// Every user of the business is signed out now: refresh tokens revoked (their short access tokens are
    /// rejected anyway by the "is the business active?" check on every request).
    /// </summary>
    private async Task SignOutAllUsersAsync(Guid tenantId, string reason, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await db.RefreshTokens
            .Where(t => t.RevokedAtUtc == null &&
                        db.Users.IgnoreQueryFilters().Any(u => u.Id == t.UserId && u.TenantId == tenantId))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAtUtc, now)
                .SetProperty(t => t.RevokedReason, reason), cancellationToken);
    }

    private async Task EnsureCodeFreeAsync(string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        var holder = await db.Tenants.AsNoTracking()
            .Where(t => t.Code == code && t.Id != exceptId)
            .Select(t => new { t.DeletedAtUtc })
            .FirstOrDefaultAsync(cancellationToken);
        if (holder is not null)
        {
            throw new RequestValidationException("code", holder.DeletedAtUtc is null
                ? $"The business code '{code}' is already used. Choose another."
                : $"The business code '{code}' belongs to a deleted business. Restore that business or choose another code.");
        }
    }
}
