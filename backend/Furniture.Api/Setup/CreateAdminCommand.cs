using System.Text;
using FluentValidation;
using Furniture.Application.Common;
using Furniture.Application.DTOs.Users;
using Furniture.Application.Interfaces;

namespace Furniture.Api.Setup;

/// <summary>
/// Secure one-time creation of the FIRST administrator, from the command line on the server:
///
///   dotnet run --project backend/Furniture.Api -- create-admin --username owner --full-name "Shop Owner"
///
/// The password is typed at a hidden prompt (or piped through standard input for automation).
/// It is never accepted as a command-line argument, because those are saved in shell history.
/// The command refuses to run if any Admin already exists; further users are created by an
/// Admin through the API. No web endpoint can create the first admin.
/// </summary>
internal static class CreateAdminCommand
{
    public const string Name = "create-admin";

    public static async Task<int> RunAsync(IServiceProvider rootServices, string[] args)
    {
        var userName = GetOption(args, "--username") ?? Prompt("Admin user name: ");
        var fullName = GetOption(args, "--full-name") ?? Prompt("Full name: ");
        var email = GetOption(args, "--email");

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
            var admin = await services.GetRequiredService<IUserAdminService>()
                .CreateInitialAdminAsync(request, CancellationToken.None);
            Console.WriteLine($"Administrator '{admin.UserName}' created. You can now log in.");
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

    private static string? GetOption(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static string Prompt(string label)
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
