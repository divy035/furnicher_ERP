using Furniture.Application.Common;
using Microsoft.AspNetCore.Identity;

namespace Furniture.Infrastructure.Identity;

/// <summary>Turns ASP.NET Core Identity errors into the app's standard error responses.</summary>
internal static class IdentityErrors
{
    public static void ThrowIfFailed(IdentityResult result, string field = "password")
    {
        if (result.Succeeded)
        {
            return;
        }

        if (result.Errors.Any(e => e.Code is "DuplicateUserName"))
        {
            throw new ConflictException("That user name is already taken.");
        }

        var key = result.Errors.All(e => e.Code.StartsWith("Password", StringComparison.Ordinal)) ? field : "user";
        throw new RequestValidationException(new Dictionary<string, string[]>
        {
            [key] = result.Errors.Select(e => e.Description).ToArray()
        });
    }
}
