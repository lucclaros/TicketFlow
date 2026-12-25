using Microsoft.Extensions.Options;
using Npgsql;
using Pgvector;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Api.Infrastructure;

namespace TicketFlow.Api.Features.SimilarTickets;

/// <summary>Wakes the embedder when a ticket is created.</summary>
public sealed class TicketEmbeddingQueue : WakeSignal;

/// <summary>
/// Embeds the tickets that wait, one at a time, through the AI service (R-001-5). Creating a ticket never waits
/// for it. When the service cannot be reached the tickets keep waiting; a ticket that the service cannot embed is
/// tried again later and later, and does not hold the others.
/// </summary>
public sealed partial class TicketEmbedder(
    IServiceScopeFactory scopes,
    NpgsqlDataSource dataSource,
    TicketEmbeddingQueue queue,
    IOptions<TicketEmbeddingOptions> options,
    IOptions<AiServiceOptions> aiService,
    TimeProvider clock,
    ILogger<TicketEmbedder> logger) : BackgroundService
{
    /// <summary>Leaves time to load the embedding model.</summary>
    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(1);

    /// <summary>A taken job that nobody finished, because its process stopped, can be taken again after this.</summary>
    private static readonly TimeSpan Lease = 2 * TimeLimit;

    private static readonly TimeSpan MaxServiceDelay = TimeSpan.FromMinutes(1);

    /// <summary>The last model that this process compared with the stored ones.</summary>
    private string? _checkedModel;

    private enum Outcome
    {
        Idle,
        Done,

        /// <summary>The service or the database does not answer, so any other ticket would fail too.</summary>
        Unavailable,
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled || !aiService.Value.IsConfigured)
        {
            LogOff(logger);
            return;
        }

        var poll = TimeSpan.FromSeconds(options.Value.PollSeconds);
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            Outcome outcome;
            try
            {
                outcome = await EmbedNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                LogFailed(logger, error);
                outcome = Outcome.Unavailable;
            }

            switch (outcome)
            {
                case Outcome.Done:
                    failures = 0;
                    break;
                case Outcome.Idle:
                    await queue.WaitAsync(poll, stoppingToken);
                    break;
                default:
                    // Not the queue: a new ticket does not bring the service back.
                    var delay = poll * Math.Pow(2, Math.Min(failures++, 10));
                    await Task.Delay(delay < MaxServiceDelay ? delay : MaxServiceDelay, clock, stoppingToken)
                        .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    break;
            }
        }
    }

    private async Task<Outcome> EmbedNextAsync(CancellationToken stoppingToken)
    {
        if (await TakeAsync(stoppingToken) is not { } job)
        {
            return Outcome.Idle;
        }

        try
        {
            using var limit = new CancellationTokenSource(TimeLimit, clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, limit.Token);
            await using var scope = scopes.CreateAsyncScope();
            var answer = await scope.ServiceProvider.GetRequiredService<AiServiceClient>()
                .EmbedAsync($"{job.Title}\n{job.Description}", linked.Token);
            if (answer is not { Model.Length: > 0 and <= TicketEmbedding.ModelMaxLength, Embedding: { } values }
                || values.Length != AiSchema.EmbeddingDimensions
                || !values.All(float.IsFinite))
            {
                throw new AiServiceException(AiRunErrors.InvalidAnswer, "The answer is not an embedding.");
            }

            await StoreAsync(job.TicketId, answer.Model, new Vector(values), stoppingToken);
            await WarnAboutOtherModelsAsync(answer.Model, stoppingToken);
            return Outcome.Done;
        }
        catch (AiServiceException error) when (error.Code == AiRunErrors.InvalidAnswer)
        {
            // Perhaps only this ticket: it waits a minute, then two, up to a day.
            var delay = TimeSpan.FromMinutes(Math.Min(Math.Pow(2, Math.Min(job.Attempts, 20)), 24 * 60));
            await PutBackAsync(job.TicketId, job.Attempts + 1, delay, stoppingToken);
            LogRefused(logger, job.TicketId, error.Message, delay.TotalMinutes);
            return Outcome.Done;
        }
        catch (Exception error) when (error is AiServiceException or OperationCanceledException
            && !stoppingToken.IsCancellationRequested)
        {
            await PutBackAsync(job.TicketId, job.Attempts, TimeSpan.Zero, stoppingToken);
            LogUnavailable(logger, error is AiServiceException ? error.Message : "It took too long.");
            return Outcome.Unavailable;
        }
    }

    /// <summary>The job that has waited longest, if any is due. Another process never takes the same one.</summary>
    private async Task<Job?> TakeAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var command = dataSource.CreateCommand(
            """
            UPDATE ai."TicketEmbeddingJobs" AS j SET "NextAttemptAt" = $1
            FROM "Tickets" AS t
            WHERE t."Id" = j."TicketId" AND j."TicketId" = (
                SELECT "TicketId" FROM ai."TicketEmbeddingJobs"
                WHERE "NextAttemptAt" <= $2
                ORDER BY "NextAttemptAt", "TicketId"
                LIMIT 1
                FOR UPDATE SKIP LOCKED)
            RETURNING j."TicketId", j."Attempts", t."Title", t."Description"
            """);
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = now + Lease });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = now });

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new Job(reader.GetGuid(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3))
            : null;
    }

    private async Task StoreAsync(Guid ticketId, string model, Vector embedding, CancellationToken cancellationToken)
    {
        // One statement, so that both happen or neither does.
        await using var command = dataSource.CreateCommand(
            """
            WITH done AS (DELETE FROM ai."TicketEmbeddingJobs" WHERE "TicketId" = $1)
            INSERT INTO ai."TicketEmbeddings" ("TicketId", "Embedding", "Model", "UpdatedAt")
            VALUES ($1, $2, $3, $4)
            ON CONFLICT ("TicketId") DO UPDATE SET
                "Embedding" = excluded."Embedding", "Model" = excluded."Model", "UpdatedAt" = excluded."UpdatedAt"
            """);
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ticketId });
        command.Parameters.Add(new NpgsqlParameter { Value = embedding });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = model });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = clock.GetUtcNow() });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// After a change of model, the tickets of the old one are not compared with the new ones, and nothing on the page
    /// says so (R-022-2). Once per process and model.
    /// </summary>
    private async Task WarnAboutOtherModelsAsync(string model, CancellationToken cancellationToken)
    {
        if (_checkedModel == model)
        {
            return;
        }

        await using var command = dataSource.CreateCommand(
            """SELECT count(*) FROM ai."TicketEmbeddings" WHERE "Model" <> $1""");
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = model });
        var others = (long)(await command.ExecuteScalarAsync(cancellationToken))!;
        _checkedModel = model;
        if (others > 0)
        {
            LogOtherModels(logger, others, model);
        }
    }

    private async Task PutBackAsync(Guid ticketId, int attempts, TimeSpan delay, CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(
            """UPDATE ai."TicketEmbeddingJobs" SET "Attempts" = $2, "NextAttemptAt" = $3 WHERE "TicketId" = $1""");
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ticketId });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = attempts });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = clock.GetUtcNow() + delay });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Tickets are not embedded: there is no AI service configured, or TicketEmbeddings:Enabled is false.")]
    private static partial void LogOff(ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "{Count} tickets have embeddings of another model than {Model}, so they are not compared with the new "
            + "ones. Run: tickets embed --all")]
    private static partial void LogOtherModels(ILogger logger, long count, string model);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not embed the tickets that wait.")]
    private static partial void LogFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The tickets wait for their embeddings: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Ticket {TicketId} could not be embedded: {Reason} Trying again in {DelayMinutes} min.")]
    private static partial void LogRefused(ILogger logger, Guid ticketId, string reason, double delayMinutes);

    private sealed record Job(Guid TicketId, int Attempts, string Title, string Description);
}
