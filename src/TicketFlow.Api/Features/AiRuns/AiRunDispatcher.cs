using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.GitHubIssues;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// Sends queued runs to the AI service, at most <see cref="AiRunOptions.MaxConcurrentRuns"/> at a time, and
/// stores how each ended (AD-11). Each run gets a delegated token of the person who started it, created when
/// it is sent, valid for the run's time limit plus a margin, and revoked when the run ends (R-001-7).
/// </summary>
/// <remarks>
/// One API process is assumed. When it starts, a run still marked as running was lost by a process that
/// stopped, so it is failed as interrupted, and its token revoked.
/// </remarks>
public sealed partial class AiRunDispatcher(
    IServiceScopeFactory scopes,
    NpgsqlDataSource dataSource,
    AiRunQueue queue,
    IOptions<AiRunOptions> options,
    TimeProvider clock,
    ILogger<AiRunDispatcher> logger) : BackgroundService
{
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(1);

    // Storing an outcome must not wait for the stopping host, but must not hang either.
    private static readonly TimeSpan StoreTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan AnswerMargin = TimeSpan.FromSeconds(5);

    private int _failuresInARow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.DispatcherEnabled)
        {
            LogDisabled(logger);
            return;
        }

        if (!await RecoverAsync(stoppingToken))
        {
            return;
        }

        var running = new List<Task>();
        Task? wake = null;
        while (!stoppingToken.IsCancellationRequested)
        {
            running.RemoveAll(task => task.IsCompleted);

            while (running.Count < options.Value.MaxConcurrentRuns
                && await TryClaimAsync(stoppingToken) is { } run)
            {
                running.Add(RunAsync(run, stoppingToken));
            }

            // Wait for a queued run, a finished run or the next poll, whichever comes first.
            // A wait that has not finished is kept: left behind, it would take the next run's signal, and that
            // run would wait for the poll (R-012-2).
            wake ??= queue.WaitAsync(PollDelay(), stoppingToken);
            await (running.Count == 0 ? wake : Task.WhenAny(wake, Task.WhenAny(running)));
            if (wake.IsCompleted)
            {
                wake = null;
            }
        }

        // Each run in progress sees the stop, and stores itself as interrupted.
        await Task.WhenAll(running);
    }

    private TimeSpan PollDelay()
    {
        var poll = TimeSpan.FromSeconds(options.Value.PollSeconds);
        if (_failuresInARow == 0)
        {
            return poll;
        }

        // The database is not answering: try less often, up to once a minute.
        var backoff = poll * Math.Pow(2, Math.Min(_failuresInARow, 10));
        return backoff < MaxRetryDelay ? backoff : MaxRetryDelay;
    }

    /// <summary>Fails the runs that a stopped process left running, and revokes their tokens.</summary>
    private async Task<bool> RecoverAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = clock.GetUtcNow();
                await using var connection = await dataSource.OpenConnectionAsync(stoppingToken);
                await using var transaction = await connection.BeginTransactionAsync(stoppingToken);

                // GREATEST keeps the lifecycle check true if the clock went back since the run started.
                await using var fail = new NpgsqlCommand(
                    """
                    UPDATE "AiRuns"
                    SET "Status" = $1, "FinishedAt" = GREATEST($2, "StartedAt"), "ErrorCode" = $3, "Error" = $4
                    WHERE "Status" = $5
                    """,
                    connection,
                    transaction);
                fail.Parameters.Add(new NpgsqlParameter<int> { TypedValue = (int)AiRunStatus.Failed });
                fail.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = now });
                fail.Parameters.Add(new NpgsqlParameter<string> { TypedValue = AiRunErrors.Interrupted });
                fail.Parameters.Add(new NpgsqlParameter<string>
                {
                    TypedValue = AiRunErrors.Describe(AiRunErrors.Interrupted),
                });
                fail.Parameters.Add(new NpgsqlParameter<int> { TypedValue = (int)AiRunStatus.Running });
                var interrupted = await fail.ExecuteNonQueryAsync(stoppingToken);

                // No run is in progress now, so no delegated token should work: a finished run's token
                // whose revocation failed is revoked as well.
                await using var revoke = new NpgsqlCommand(
                    """
                    UPDATE "AccessTokens" AS t SET "RevokedAt" = $1
                    FROM "AiRuns" AS r
                    WHERE t."RunId" = r."Id" AND t."RevokedAt" IS NULL AND r."Status" IN ($2, $3)
                    """,
                    connection,
                    transaction);
                revoke.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = now });
                revoke.Parameters.Add(new NpgsqlParameter<int> { TypedValue = (int)AiRunStatus.Succeeded });
                revoke.Parameters.Add(new NpgsqlParameter<int> { TypedValue = (int)AiRunStatus.Failed });
                var revoked = await revoke.ExecuteNonQueryAsync(stoppingToken);

                await transaction.CommitAsync(stoppingToken);
                _failuresInARow = 0;
                LogRecovered(logger, interrupted, revoked);
                return true;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception error)
            {
                _failuresInARow++;
                var delay = PollDelay();
                LogRecoveryFailed(logger, error, delay.TotalSeconds);
                await queue.WaitAsync(delay, stoppingToken);
            }
        }

        return false;
    }

    /// <summary>Takes the oldest queued run, if any. Another process never takes the same one.</summary>
    private async Task<ClaimedRun?> TryClaimAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var command = dataSource.CreateCommand(
                """
                UPDATE "AiRuns" SET "Status" = $1, "StartedAt" = $2
                WHERE "Id" = (
                    SELECT "Id" FROM "AiRuns"
                    WHERE "Status" = $3
                    ORDER BY "CreatedAt", "Id"
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED)
                RETURNING "Id", "Kind", "TicketId", "RequestedById", "Question"
                """);
            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = (int)AiRunStatus.Running });
            command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = clock.GetUtcNow() });
            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = (int)AiRunStatus.Queued });

            await using var reader = await command.ExecuteReaderAsync(stoppingToken);
            var run = await reader.ReadAsync(stoppingToken)
                ? new ClaimedRun(
                    reader.GetGuid(0),
                    (AiRunKind)reader.GetInt32(1),
                    await reader.IsDBNullAsync(2, stoppingToken) ? null : reader.GetGuid(2),
                    reader.GetGuid(3),
                    await reader.IsDBNullAsync(4, stoppingToken) ? null : reader.GetString(4))
                : null;

            _failuresInARow = 0;
            return run;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception error)
        {
            _failuresInARow++;
            LogClaimFailed(logger, error);
            return null;
        }
    }

    private async Task RunAsync(ClaimedRun run, CancellationToken stoppingToken)
    {
        // Off the dispatcher's loop, so a slow start does not hold the other runs.
        await Task.Yield();

        var settings = options.Value;
        var limit = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        using var timeout = new CancellationTokenSource(limit, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeout.Token);
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;

        LogStarted(logger, run.Id, run.Kind);
        AiRunOutcome outcome;
        try
        {
            outcome = await ExecuteAsync(
                run, services, limit, limit + TimeSpan.FromSeconds(settings.TokenMarginSeconds), linked.Token);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            outcome = AiRunOutcome.Failed(AiRunErrors.Interrupted);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            outcome = AiRunOutcome.Failed(AiRunErrors.Timeout);
        }
        catch (AiServiceException error)
        {
            LogServiceFailed(logger, run.Id, error.Code, error.Message);
            outcome = AiRunOutcome.Failed(error.Code);
        }
        catch (Exception error)
        {
            LogUnexpected(logger, error, run.Id);
            outcome = AiRunOutcome.Failed(AiRunErrors.Internal);
        }

        await FinishAsync(run, outcome, services.GetRequiredService<AppDbContext>());
    }

    private static async Task<AiRunOutcome> ExecuteAsync(
        ClaimedRun run,
        IServiceProvider services,
        TimeSpan timeLimit,
        TimeSpan tokenLifetime,
        CancellationToken cancellationToken)
    {
        var service = services.GetRequiredService<IOptions<AiServiceOptions>>().Value;
        if (!service.IsConfigured)
        {
            return AiRunOutcome.Failed(AiRunErrors.NotConfigured);
        }

        // The AI service searches the knowledge base itself, not through the API, so the audiences come from the
        // person's role as it is now (AD-04), and the documents that the result cites are checked below.
        var database = services.GetRequiredService<AppDbContext>();
        var role = await RoleOfAsync(database, run.RequestedById, cancellationToken);
        if (role is null || !new Actor(run.RequestedById, role).IsSupportStaff)
        {
            return AiRunOutcome.Failed(AiRunErrors.AccessDenied);
        }

        var audiences = KbSearchController.AudiencesOf(new Actor(run.RequestedById, role));
        var categories = run.Kind is AiRunKind.Analyze or AiRunKind.Triage
            ? await database.Categories
                .Where(c => c.IsActive)
                .OrderBy(c => c.Name)
                .Select(c => c.Name)
                .ToArrayAsync(cancellationToken)
            : null;
        var triage = run.Kind == AiRunKind.Triage;
        var assignees = triage
            ? await TriageTools.AssigneesAsync(database, run.RequestedById, cancellationToken)
            : null;

        var github = services.GetRequiredService<IOptions<GitHubOptions>>().Value;
        var gitHubIssue = triage
            && await GitHubIssueStore.CanProposeAsync(database, github, run.TicketId!.Value, cancellationToken);

        var token = await services.GetRequiredService<AccessTokenService>().CreateDelegatedAsync(
            run.RequestedById, run.Id, Scopes(run.Kind), tokenLifetime, cancellationToken);

        var answer = await services.GetRequiredService<AiServiceClient>().RunAsync(
            new AiServiceRunRequest(
                run.Id,
                WireKind(run.Kind),
                run.TicketId,
                run.Question,
                [.. audiences.Select(a => a.ToString())],
                categories,
                ServiceLimit(timeLimit).TotalSeconds,
                assignees,
                triage ? TriageTools.For(role, gitHubIssue) : null),
            token.Token,
            cancellationToken);

        var outcome = AiRunOutcome.From(run.Kind, answer, categories ?? [], [token.Token, service.ServiceKey!]);
        if (outcome.CitedDocuments() is { Count: > 0 } cited
            && await database.KbDocuments.CountAsync(
                d => cited.Contains(d.Id) && audiences.Contains(d.Audience), cancellationToken) != cited.Count)
        {
            throw new AiServiceException(
                AiRunErrors.InvalidAnswer, "The answer cites a document that is gone or that its reader may not see.");
        }

        if (answer.Proposals is not { Length: > 0 } proposed)
        {
            return outcome;
        }

        // A model can be talked into anything, so the ones that are not valid are left out, and the trace says it.
        var kept = await ProposalIntake.CheckAsync(
            database, github, run.TicketId!.Value, proposed, cancellationToken);
        var summary = kept.Count == proposed.Length
            ? $"The API accepted the {proposed.Length} proposed actions, for a person to decide."
            : $"The API accepted {kept.Count} of the {proposed.Length} proposed actions: the others were not valid for this ticket.";
        return outcome with
        {
            Steps = [.. outcome.Steps, new AiServiceStep("deterministic", "accept_proposals", summary, 0)],
            TicketVersion = kept.Count > 0 ? answer.TicketVersion : null,
            Proposals = kept,
        };
    }

    /// <summary>
    /// What the AI service gets: a little less than the run's limit, so that a run it stops in time still
    /// arrives with its trace.
    /// </summary>
    private static TimeSpan ServiceLimit(TimeSpan timeLimit) =>
        timeLimit > 2 * AnswerMargin ? timeLimit - AnswerMargin : timeLimit / 2;

    private static Task<string?> RoleOfAsync(AppDbContext database, Guid userId, CancellationToken cancellationToken) =>
        database.UserRoles
            .Where(link => link.UserId == userId)
            .Join(database.Roles, link => link.RoleId, role => role.Id, (_, role) => role.Name)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>What a run may read through the API, and nothing more (AD-02).</summary>
    private static string[] Scopes(AiRunKind kind) => kind switch
    {
        AiRunKind.Analyze or AiRunKind.Triage => [AccessTokenScopes.TicketsRead],
        AiRunKind.Answer => [AccessTokenScopes.KnowledgeBaseRead],
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown run kind."),
    };

    private static string WireKind(AiRunKind kind) => kind switch
    {
        AiRunKind.Analyze => "analyze",
        AiRunKind.Answer => "answer",
        AiRunKind.Triage => "triage",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown run kind."),
    };

    /// <summary>Stores the outcome, the trace and the model calls, and revokes the run's token, at once.</summary>
    private async Task FinishAsync(ClaimedRun run, AiRunOutcome outcome, AppDbContext database)
    {
        using var storing = new CancellationTokenSource(StoreTimeout);
        try
        {
            LogStored(run.Id, outcome, await StoreAsync(run, outcome, database, storing.Token));
            return;
        }
        catch (Exception error)
        {
            LogStoreFailed(logger, error, run.Id);
        }

        // The outcome did not fit, or the database failed: fail the run plainly, and revoke its token.
        try
        {
            using var fallback = new CancellationTokenSource(StoreTimeout);
            database.ChangeTracker.Clear();
            var failed = AiRunOutcome.Failed(AiRunErrors.Internal);
            LogStored(run.Id, failed, await StoreAsync(run, failed, database, fallback.Token));
        }
        catch (Exception error)
        {
            // The token expires on its own, and the next start fails the run as interrupted.
            LogLost(logger, error, run.Id);
        }
    }

    private void LogStored(Guid runId, AiRunOutcome outcome, bool stored)
    {
        if (!stored)
        {
            LogAlreadyEnded(logger, runId);
        }
        else if (outcome.Status == AiRunStatus.Succeeded)
        {
            LogSucceeded(logger, runId);
        }
        else
        {
            LogFailed(logger, runId, outcome.ErrorCode);
        }
    }

    /// <summary>Returns false when the run had already ended, so only its token was revoked.</summary>
    private async Task<bool> StoreAsync(
        ClaimedRun run, AiRunOutcome outcome, AppDbContext database, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);

        // Only while the run is still running here: nothing else may have ended it.
        var ended = await database.AiRuns
            .Where(r => r.Id == run.Id && r.Status == AiRunStatus.Running)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(r => r.Status, outcome.Status)
                    .SetProperty(r => r.FinishedAt, r => r.StartedAt > now ? r.StartedAt : now)
                    .SetProperty(r => r.ErrorCode, outcome.ErrorCode)
                    .SetProperty(r => r.Error, outcome.Error)
                    .SetProperty(r => r.Result, outcome.Result)
                    .SetProperty(r => r.TicketVersion, (long?)outcome.TicketVersion),
                cancellationToken);

        if (ended == 1)
        {
            database.AiRunSteps.AddRange(outcome.Steps.Select((step, ordinal) => new AiRunStep
            {
                Id = Guid.CreateVersion7(now),
                RunId = run.Id,
                Ordinal = ordinal,
                Kind = step.Kind == "model" ? AiRunStepKind.Model : AiRunStepKind.Deterministic,
                Name = step.Name!,
                Summary = step.Summary!,
                DurationMs = step.DurationMs,
            }));
            database.LlmCalls.AddRange(outcome.LlmCalls.Select((call, ordinal) => new LlmCall
            {
                Id = Guid.CreateVersion7(now),
                RunId = run.Id,
                Ordinal = ordinal,
                Provider = call.Provider!,
                Model = call.Model!,
                Purpose = call.Purpose!,
                InputTokens = call.InputTokens,
                OutputTokens = call.OutputTokens,
                LatencyMs = call.LatencyMs,
                Attempts = call.Attempts,
                Cost = call.Cost,
                ErrorCode = call.Error,
            }));
            database.ActionProposals.AddRange(outcome.Proposals.Select((proposal, ordinal) => new ActionProposal
            {
                Id = Guid.CreateVersion7(now),
                RunId = run.Id,
                Ordinal = ordinal,
                Kind = proposal.Kind,
                Payload = JsonSerializer.Serialize(proposal.Payload, ActionProposal.PayloadJson),
                Rationale = proposal.Rationale,
                Status = ActionProposalStatus.Pending,
                CreatedAt = now,
                ExpiresAt = now + ActionProposal.Lifetime,
            }));
            await database.SaveChangesAsync(cancellationToken);
        }

        await database.AccessTokens
            .Where(t => t.RunId == run.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAt, now), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ended == 1;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The AI run dispatcher is off (AiRuns:DispatcherEnabled).")]
    private static partial void LogDisabled(ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "AI runs recovered at startup: {Interrupted} interrupted, {Revoked} tokens revoked.")]
    private static partial void LogRecovered(ILogger logger, int interrupted, int revoked);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Could not recover the AI runs at startup. Trying again in {DelaySeconds} s.")]
    private static partial void LogRecoveryFailed(ILogger logger, Exception error, double delaySeconds);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not take a queued AI run.")]
    private static partial void LogClaimFailed(ILogger logger, Exception error);

    [LoggerMessage(Level = LogLevel.Information, Message = "AI run {RunId} ({Kind}) started.")]
    private static partial void LogStarted(ILogger logger, Guid runId, AiRunKind kind);

    [LoggerMessage(Level = LogLevel.Information, Message = "AI run {RunId} succeeded.")]
    private static partial void LogSucceeded(ILogger logger, Guid runId);

    [LoggerMessage(Level = LogLevel.Information, Message = "AI run {RunId} failed: {ErrorCode}.")]
    private static partial void LogFailed(ILogger logger, Guid runId, string? errorCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI run {RunId} had already ended: its outcome was not stored.")]
    private static partial void LogAlreadyEnded(ILogger logger, Guid runId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI run {RunId} failed with {ErrorCode}: {Reason}")]
    private static partial void LogServiceFailed(ILogger logger, Guid runId, string errorCode, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "AI run {RunId} failed unexpectedly.")]
    private static partial void LogUnexpected(ILogger logger, Exception error, Guid runId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not store the outcome of AI run {RunId}.")]
    private static partial void LogStoreFailed(ILogger logger, Exception error, Guid runId);

    [LoggerMessage(
        Level = LogLevel.Critical,
        Message = "AI run {RunId} stays marked as running, and its token unrevoked until it expires.")]
    private static partial void LogLost(ILogger logger, Exception error, Guid runId);

    private sealed record ClaimedRun(Guid Id, AiRunKind Kind, Guid? TicketId, Guid RequestedById, string? Question);
}
