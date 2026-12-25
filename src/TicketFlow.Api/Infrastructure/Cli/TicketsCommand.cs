using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Infrastructure.Cli;

/// <summary>
/// tickets embed: queues the tickets without an embedding, such as those older than the AI service, or every
/// ticket with --all, for a new embedding model. The API embeds them while it runs.
/// </summary>
public static class TicketsCommand
{
    public static async Task<int> RunAsync(
        string[] args, IServiceProvider services, TimeProvider clock, TextWriter output)
    {
        if (args is not (["tickets", "embed"] or ["tickets", "embed", "--all"]))
        {
            output.WriteLine("Usage: tickets embed [--all]");
            return 2;
        }

        var all = args.Length == 3;
        var now = clock.GetUtcNow();
        await using var scope = services.CreateAsyncScope();

        // A ticket that already waits is tried again now.
        var queued = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.ExecuteSqlAsync(
            $"""
            INSERT INTO ai."TicketEmbeddingJobs" ("TicketId", "Attempts", "NextAttemptAt")
            SELECT t."Id", 0, {now} FROM "Tickets" AS t
            WHERE {all} OR NOT EXISTS (SELECT 1 FROM ai."TicketEmbeddings" AS e WHERE e."TicketId" = t."Id")
            ON CONFLICT ("TicketId") DO UPDATE SET "Attempts" = 0, "NextAttemptAt" = excluded."NextAttemptAt"
            """);

        output.WriteLine($"{queued} ticket(s) wait for an embedding. The API embeds them while it runs with an AI service.");
        return 0;
    }
}
