using System.Text;
using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;
using Furniture.Application.Validators;
using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Api.Setup;

/// <summary>
/// Secure one-time setup commands, run from the command line on the server:
///
///   create-super-admin --username root --full-name "Platform Owner"
///       The FIRST Super Admin (platform owner). Refuses if one already exists. The Super Admin
///       then creates businesses (tenants) and their first Admin from the app.
///
///   create-admin --tenant main --business-name "My Shop" --username owner --full-name "Shop Owner"
///       The first Admin of ONE business. If the business code does not exist yet, the business is
///       created. Refuses if that business already has an Admin. (--tenant defaults to "main".)
///
/// The password is typed at a hidden prompt (or piped through standard input for automation).
/// It is never accepted as a command-line argument, because those are saved in shell history.
/// No web endpoint can create the first Super Admin.
/// </summary>
internal static class CreateAdminCommand
{
    public const string Name = "create-admin";
    public const string SuperAdminName = "create-super-admin";
    public const string DefaultTenantCode = "main";

    public static async Task<int> RunSuperAdminAsync(IServiceProvider rootServices, string[] args)
    {
        var userName = GetOption(args, "--username") ?? Prompt("Super Admin user name: ");
        var fullName = GetOption(args, "--full-name") ?? Prompt("Full name: ");
        var password = ReadPassword();
        if (password is null)
        {
            return 1;
        }

        using var scope = rootServices.CreateScope();
        var services = scope.ServiceProvider;
        // Same rules as any other user (name format, strong password).
        var validation = await services.GetRequiredService<IValidator<CreateUserRequest>>()
            .ValidateAsync(new CreateUserRequest(userName, fullName, null, password, Roles.Admin));
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                Console.Error.WriteLine($"- {error.ErrorMessage}");
            }
            Console.Error.WriteLine("Nothing was created.");
            return 1;
        }

        try
        {
            var user = await services.GetRequiredService<ITenantAdminService>()
                .CreateInitialSuperAdminAsync(userName, fullName, password, CancellationToken.None);
            Console.WriteLine($"Super Admin '{user.UserName}' created. Log in WITHOUT a business code.");
            return 0;
        }
        catch (RequestValidationException ex)
        {
            foreach (var message in ex.Errors.SelectMany(e => e.Value))
            {
                Console.Error.WriteLine($"- {message}");
            }
            Console.Error.WriteLine("Nothing was created.");
            return 1;
        }
        catch (AppException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    internal static string? ReadPassword()
    {
        if (Console.IsInputRedirected)
        {
            return (Console.ReadLine() ?? string.Empty).TrimStart('﻿').TrimEnd('\r', '\n');
        }
        var password = ReadHidden("Password (min 10 chars, upper + lower + digit): ");
        if (ReadHidden("Confirm password: ") != password)
        {
            Console.Error.WriteLine("Passwords do not match. Nothing was created.");
            return null;
        }
        return password;
    }

    public static async Task<int> RunAsync(IServiceProvider rootServices, string[] args)
    {
        var tenantCode = TenantRules.NormalizeCode(GetOption(args, "--tenant") ?? DefaultTenantCode);
        var businessName = GetOption(args, "--business-name");
        var userName = GetOption(args, "--username") ?? Prompt("Admin user name: ");
        var fullName = GetOption(args, "--full-name") ?? Prompt("Full name: ");
        var email = GetOption(args, "--email");
        if (!TenantRules.IsValidCode(tenantCode))
        {
            Console.Error.WriteLine(TenantRules.CodeHint);
            return 1;
        }

        string password;
        if (Console.IsInputRedirected)
        {
            // Some shells (e.g. Windows PowerShell with UTF-8 output) put an invisible byte-order
            // mark (U+FEFF) in front of piped text. Strip it, or it silently becomes part of the password.
            password = (Console.ReadLine() ?? string.Empty).TrimStart('﻿').TrimEnd('\r', '\n');
        }
        else
        {
            password = ReadHidden("Password (min 10 chars, upper + lower + digit): ");
            if (ReadHidden("Confirm password: ") != password)
            {
                Console.Error.WriteLine("Passwords do not match. Nothing was created.");
                return 1;
            }
        }

        var request = new CreateUserRequest(userName, fullName, email, password, Roles.Admin);

        using var scope = rootServices.CreateScope();
        var services = scope.ServiceProvider;

        var validation = await services.GetRequiredService<IValidator<CreateUserRequest>>().ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var error in validation.Errors)
            {
                Console.Error.WriteLine($"- {error.ErrorMessage}");
            }
            Console.Error.WriteLine("Nothing was created.");
            return 1;
        }

        try
        {
            // Find the business, or create it (with its settings and number counters).
            var db = services.GetRequiredService<AppDbContext>();
            var tenant = await db.Tenants.SingleOrDefaultAsync(t => t.Code == tenantCode);
            if (tenant is null)
            {
                tenant = TenantSetup.AddTenant(db, tenantCode,
                    string.IsNullOrWhiteSpace(businessName) ? tenantCode : businessName.Trim());
                await db.SaveChangesAsync();
                Console.WriteLine($"Business '{tenant.Name}' created with code '{tenant.Code}'.");
            }
            services.GetRequiredService<ITenantContext>().Set(tenant.Id, tenant.Code);

            var admin = await services.GetRequiredService<IUserAdminService>()
                .CreateInitialAdminAsync(request, CancellationToken.None);
            Console.WriteLine($"Administrator '{admin.UserName}' created. Log in with business code '{tenant.Code}'.");
            return 0;
        }
        catch (RequestValidationException ex)
        {
            foreach (var message in ex.Errors.SelectMany(e => e.Value))
            {
                Console.Error.WriteLine($"- {message}");
            }
            Console.Error.WriteLine("Nothing was created.");
            return 1;
        }
        catch (AppException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }

    internal static string? GetOption(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    internal static string Prompt(string label)
    {
        Console.Write(label);
        return Console.ReadLine()?.Trim() ?? string.Empty;
    }

    /// <summary>Reads a line without echoing the characters to the screen.</summary>
    private static string ReadHidden(string label)
    {
        Console.Write(label);
        var buffer = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                Console.WriteLine();
                return buffer.ToString();
            }
            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                }
                continue;
            }
            if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
                Console.Write('*');
            }
        }
    }
}
