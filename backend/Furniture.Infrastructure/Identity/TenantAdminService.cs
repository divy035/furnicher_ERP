using Furniture.Application.Common;
using Furniture.Application.DTOs.Tenants;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Domain.Entities;
using Furniture.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Infrastructure.Identity;

/// <summary>
/// Tenant (business) management for the Super Admin. A new tenant is created together with its
/// settings, its number counters and its first Admin user in ONE transaction. Tenants are never
/// deleted; a deactivated tenant's users cannot log in and their open sessions stop at once.
/// The Super Admin never sees any tenant's business data — only the tenant list.
/// </summary>
public sealed class TenantAdminService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    ITenantContext tenantContext,
    IAuditLogger audit,
    TimeProvider clock) : ITenantAdminService
{
    public async Task<IReadOnlyList<TenantResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var tenants = await db.Tenants.AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new TenantResponse(t.Id, t.Code, t.Name, t.IsActive,
                db.Users.IgnoreQueryFilters().Count(u => u.TenantId == t.Id), t.CreatedAtUtc))
            .ToListAsync(cancellationToken);
        return tenants;
    }

    public async Task<TenantResponse> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await db.Tenants.AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new TenantResponse(t.Id, t.Code, t.Name, t.IsActive,
                db.Users.IgnoreQueryFilters().Count(u => u.TenantId == t.Id), t.CreatedAtUtc))
            .SingleOrDefaultAsync(cancellationToken)
        ?? throw new NotFoundException("Business not found.");

    public async Task<TenantResponse> CreateAsync(CreateTenantRequest request, CancellationToken cancellationToken)
    {
        var code = TenantRules.NormalizeCode(request.Code);
        var name = TextInput.CleanLine(request.Name)!;
        await EnsureCodeFreeAsync(code, null, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var tenant = TenantSetup.AddTenant(db, code, name);

        // Work "inside" the new tenant while creating its first Admin, so the user and the
        // user-name check belong to that business. Always switch back afterwards.
        var (previousId, previousCode) = (tenantContext.TenantId, tenantContext.TenantCode);
        tenantContext.Set(tenant.Id, tenant.Code);
        try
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
        }
        finally
        {
            tenantContext.Set(previousId, previousCode);
        }

        audit.Add("Tenant.Created", "Tenant", tenant.Id.ToString(),
            $"Business '{tenant.Name}' (code '{tenant.Code}') created with Admin '{request.AdminUserName.Trim()}'.");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetAsync(tenant.Id, cancellationToken);
    }

    public async Task<TenantResponse> UpdateAsync(Guid id, UpdateTenantRequest request, CancellationToken cancellationToken)
    {
        var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Id == id, cancellationToken)
            ?? throw new NotFoundException("Business not found.");
        var code = TenantRules.NormalizeCode(request.Code);
        await EnsureCodeFreeAsync(code, id, cancellationToken);

        var before = $"'{tenant.Name}' (code '{tenant.Code}', {(tenant.IsActive ? "active" : "inactive")})";
        var deactivating = tenant.IsActive && !request.IsActive;

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        tenant.Code = code;
        tenant.Name = TextInput.CleanLine(request.Name)!;
        tenant.IsActive = request.IsActive;

        if (deactivating)
        {
            // Sign every user of the business out: their refresh tokens stop working now
            // (their short access tokens are rejected by the "is the business active?" check).
            var now = clock.GetUtcNow().UtcDateTime;
            await db.RefreshTokens
                .Where(t => t.RevokedAtUtc == null &&
                            db.Users.IgnoreQueryFilters().Any(u => u.Id == t.UserId && u.TenantId == id))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.RevokedAtUtc, now)
                    .SetProperty(t => t.RevokedReason, "Business deactivated"), cancellationToken);
        }

        audit.Add("Tenant.Updated", "Tenant", id.ToString(),
            $"Before: {before}. After: '{tenant.Name}' (code '{tenant.Code}', {(tenant.IsActive ? "active" : "inactive")}).");
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await GetAsync(id, cancellationToken);
    }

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

    private async Task EnsureCodeFreeAsync(string code, Guid? exceptId, CancellationToken cancellationToken)
    {
        if (await db.Tenants.AnyAsync(t => t.Code == code && t.Id != exceptId, cancellationToken))
        {
            throw new RequestValidationException("code", $"The business code '{code}' is already used. Choose another.");
        }
    }
}
