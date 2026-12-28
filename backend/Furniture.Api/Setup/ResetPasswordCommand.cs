using Furniture.Application.Common;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Infrastructure.Data;
using Furniture.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Api.Setup;

/// <summary>
/// For when a password is forgotten and nobody else can reset it from the app. Run on the server:
///
///   reset-password --tenant main --username divym     (a user of business "main")
///   reset-password --super-admin --username superadmin (the platform Super Admin)
///
/// The NEW password is typed at a hidden prompt (twice), or piped through standard input for automation;
/// it is never a command-line argument. The same rules as the in-app reset apply: password policy,
/// lockout cleared, every open session of that user signed out, and an audit record written.
/// Only someone who can run commands on the server (and so already has the database) can use this.
/// </summary>
internal static class ResetPasswordCommand
{
    public const string Name = "reset-password";

    public static async Task<int> RunAsync(IServiceProvider rootServices, string[] args)
    {
        var superAdmin = args.Contains("--super-admin");
        var tenantCode = superAdmin
            ? null
            : TenantRules.NormalizeCode(CreateAdminCommand.GetOption(args, "--tenant") ?? CreateAdminCommand.DefaultTenantCode);
        var userName = CreateAdminCommand.GetOption(args, "--username") ?? CreateAdminCommand.Prompt("User name: ");

        using var scope = rootServices.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        var tenantContext = services.GetRequiredService<ITenantContext>();

        if (tenantCode is not null)
        {
            var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Code == tenantCode);
            if (tenant is null)
            {
                Console.Error.WriteLine($"No business with code '{tenantCode}'. Nothing was changed.");
                return 1;
            }
            tenantContext.Set(tenant.Id, tenant.Code);
        }

        // The user is looked up INSIDE that business only (or among platform users for --super-admin).
        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByNameAsync(userName.Trim());
        if (user is null)
        {
            Console.Error.WriteLine(tenantCode is null
                ? $"No Super Admin called '{userName.Trim()}'. Nothing was changed."
                : $"No user '{userName.Trim()}' in business '{tenantCode}'. Nothing was changed.");
            return 1;
        }

        Console.WriteLine($"Setting a new password for '{user.UserName}' ({user.FullName})"
            + (tenantCode is null ? " — Super Admin." : $" in business '{tenantCode}'."));
        var password = CreateAdminCommand.ReadPassword();
        if (password is null)
        {
            return 1;
        }

        try
        {
            await services.GetRequiredService<IUserAdminService>()
                .ResetPasswordAsync(user.Id, new ResetPasswordRequest(password), CancellationToken.None);
        }
        catch (RequestValidationException ex)
        {
            foreach (var message in ex.Errors.SelectMany(e => e.Value))
            {
                Console.Error.WriteLine($"- {message}");
            }
            Console.Error.WriteLine("Nothing was changed.");
            return 1;
        }
        catch (AppException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }

        Console.WriteLine("Password changed. Any open sessions of this user were signed out.");
        if (!user.IsActive)
        {
            Console.WriteLine("Note: this user is DEACTIVATED, so they still cannot log in until an Admin activates them.");
        }
        Console.WriteLine(tenantCode is null
            ? "Log in with an EMPTY business code."
            : $"Log in with business code '{tenantCode}'.");
        return 0;
    }
}
