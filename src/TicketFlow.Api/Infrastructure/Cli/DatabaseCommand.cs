using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Infrastructure.Cli;

/// <summary>database migrate: applies the pending migrations. The API never does it by itself.</summary>
public static class DatabaseCommand
{
    public static async Task<int> RunAsync(string[] args, IServiceProvider services, TextWriter output)
    {
        if (args is not ["database", "migrate"])
        {
            output.WriteLine("Usage: database migrate");
            return 2;
        }

        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
        var pending = (await database.GetPendingMigrationsAsync()).Count();

        await database.MigrateAsync();

        output.WriteLine(pending == 0 ? "The database is up to date." : $"Applied {pending} migration(s).");
        return 0;
    }
}
