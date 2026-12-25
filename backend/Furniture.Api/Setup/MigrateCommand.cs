using Furniture.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Furniture.Api.Setup;

/// <summary>
/// Creates the database (if it does not exist) and applies every pending migration, then exits:
///
///   dotnet Furniture.Api.dll migrate
///
/// A server that only has the published release has no "dotnet ef" tool, so this is how the
/// database is created/updated on deployment. It is safe to run again and again: when nothing is
/// pending it changes nothing. It never deletes data. Back up the database first (docs/BACKUP.md).
/// The connection password is never printed — only the server and database name.
/// </summary>
internal static class MigrateCommand
{
    public const string Name = "migrate";

    public static async Task<int> RunAsync(IServiceProvider rootServices)
    {
        try
        {
            using var scope = rootServices.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var connection = db.Database.GetDbConnection();
            Console.WriteLine($"Database: {connection.Database} on {connection.DataSource}");

            var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
            if (pending.Count == 0)
            {
                Console.WriteLine("Nothing to do: the database is already up to date.");
                return 0;
            }

            Console.WriteLine($"Applying {pending.Count} migration(s):");
            foreach (var migration in pending)
            {
                Console.WriteLine($"  - {migration}");
            }

            await db.Database.MigrateAsync();
            Console.WriteLine("Done. The database is up to date.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Migration failed: {ex.Message}");
            Console.Error.WriteLine("Check the connection string (ConnectionStrings__DefaultConnection) and that " +
                                    "SQL Server is running, then run the command again. Already applied migrations are skipped.");
            return 1;
        }
    }
}
