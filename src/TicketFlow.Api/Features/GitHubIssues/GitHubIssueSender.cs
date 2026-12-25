using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketFlow.Api.Data;
using TicketFlow.Api.Infrastructure;

namespace TicketFlow.Api.Features.GitHubIssues;

/// <summary>Wakes the sender when an issue is approved.</summary>
public sealed class GitHubIssueQueue : WakeSignal;

/// <summary>
/// Creates the approved issues, one at a time (AD-13). GitHub has no idempotency key, and an answer can be lost after
/// the issue was created, so every attempt first looks for the ticket's marker in the repository. Only what may work
/// later is tried again.
/// </summary>
public sealed partial class GitHubIssueSender(
    IServiceScopeFactory scopes,
    GitHubIssueQueue queue,
    IOptions<GitHubOptions> options,
    TimeProvider clock,
    ILogger<GitHubIssueSender> logger) : BackgroundService
{
    /// <summary>
    /// Then a person has to approve it again. With the delays below, it is about a working day.
    /// </summary>
    public const int MaxAttempts = 10;

    /// <summary>For the look-up and the creation together.</summary>
    private static readonly TimeSpan TimeLimit = TimeSpan.FromMinutes(2);

    /// <summary>
    /// An issue that a stopped process left half sent is taken again after this. It is longer than the time limit,
    /// so that two processes never send the same one.
    /// </summary>
    private static readonly TimeSpan Lease = 2 * TimeLimit;

    /// <summary>
    /// Also the shortest wait after a request without an answer, which GitHub may still be carrying out.
    /// </summary>
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan MaxDelay = TimeSpan.FromHours(2);
    private static readonly TimeSpan MaxRequestedDelay = TimeSpan.FromHours(24);

    /// <summary>GitHub asks for a second between requests that create something.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    /// <summary>When GitHub said to wait, for all of the issues.</summary>
    private DateTimeOffset _limitedUntil = DateTimeOffset.MinValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.Mode != GitHubMode.Live)
        {
            LogOff(logger, options.Value.Mode);
            return;
        }

        var poll = TimeSpan.FromSeconds(options.Value.PollSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            var sent = false;
            try
            {
                sent = clock.GetUtcNow() >= _limitedUntil && await SendNextAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                LogFailed(logger, error);
            }

            if (sent)
            {
                await Task.Delay(Pause, clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            else
            {
                await queue.WaitAsync(poll, stoppingToken);
            }
        }
    }

    /// <summary>Returns false when no issue is due.</summary>
    private async Task<bool> SendNextAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await TakeAsync(database, stoppingToken) is not { } issue)
        {
            return false;
        }

        GitHubIssueState? state = null;
        GitHubException? failure = null;
        if (!options.Value.IsRepository(issue.Repository))
        {
            failure = new(GitHubErrors.ConfigurationChanged, canRetry: false, "It was approved for another repository.");
        }
        else
        {
            var github = scope.ServiceProvider.GetRequiredService<GitHubClient>();
            using var limit = new CancellationTokenSource(TimeLimit, clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, limit.Token);
            try
            {
                // Some minutes earlier, in case that GitHub's clock is behind.
                state = await github.FindAsync(
                    issue.Repository,
                    GitHubIssueText.Marker(issue.TicketId, issue.MarkerId),
                    issue.CreatedAt.AddMinutes(-10),
                    linked.Token);
                if (state is null)
                {
                    if (!await SetMayExistAsync(database, issue, linked.Token))
                    {
                        return true;
                    }

                    var known = issue.MayExist;
                    issue.MayExist = true;
                    try
                    {
                        state = await github.CreateAsync(issue.Repository, issue.Title, issue.Body, linked.Token);
                    }
                    catch (GitHubException refused) when (!refused.MayHaveWorked)
                    {
                        // This request created nothing. An earlier one still may have.
                        issue.MayExist = known;
                        throw;
                    }
                }
            }
            catch (GitHubException error)
            {
                failure = error;
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                failure = new(GitHubErrors.Unavailable, canRetry: true, "It took too long.");
            }
        }

        // Even while stopping: the issue exists now, and its number would have to be looked up.
        using var storing = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await StoreAsync(database, issue, state, failure, storing.Token);
        return true;
    }

    /// <summary>The issue that has waited longest, if one is due. Another process never takes the same one.</summary>
    private async Task<GitHubIssue?> TakeAsync(AppDbContext database, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var due = await database.GitHubIssues
            .FromSql(
                $"""
                SELECT * FROM "GitHubIssues" WHERE "Status" = 1 AND "NextAttemptAt" <= {now}
                ORDER BY "NextAttemptAt", "TicketId" LIMIT 1 FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
        if (due is not [var issue])
        {
            return null;
        }

        issue.Attempts++;
        issue.NextAttemptAt = now + Lease;
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return issue;
    }

    /// <summary>Returns false when another process has the issue, so this one must not send it.</summary>
    private static async Task<bool> SetMayExistAsync(
        AppDbContext database, GitHubIssue issue, CancellationToken cancellationToken) =>
        await database.GitHubIssues
            .Where(i => i.TicketId == issue.TicketId
                && i.ProposalId == issue.ProposalId
                && i.Attempts == issue.Attempts
                && i.Status == GitHubIssueStatus.Queued)
            .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.MayExist, true), cancellationToken) == 1;

    private async Task StoreAsync(
        AppDbContext database,
        GitHubIssue sent,
        GitHubIssueState? state,
        GitHubException? failure,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        database.ChangeTracker.Clear();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var rows = await database.GitHubIssues
            .FromSql($"""SELECT * FROM "GitHubIssues" WHERE "TicketId" = {sent.TicketId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        if (rows is not [var issue]
            || issue.Status != GitHubIssueStatus.Queued
            || (issue.ProposalId, issue.Attempts) != (sent.ProposalId, sent.Attempts))
        {
            // It took longer than its lease, and another process has it.
            return;
        }

        if (state is not null)
        {
            issue.MayExist = false;
            issue.Status = GitHubIssueStatus.Created;
            issue.Number = state.Number;
            issue.NextAttemptAt = null;
            issue.ErrorCode = null;
            GitHubIssueStore.Follow(database, issue, state, now);
            LogCreated(logger, issue.TicketId, issue.Repository, state.Number);
        }
        else
        {
            issue.MayExist = sent.MayExist;
            issue.ErrorCode = failure!.Code;
            if (failure.Code == GitHubErrors.RateLimited)
            {
                _limitedUntil = NextAttempt(issue.Attempts, failure.RetryAt, now);
            }

            if (failure.CanRetry && issue.Attempts < MaxAttempts)
            {
                issue.NextAttemptAt = NextAttempt(issue.Attempts, failure.RetryAt, now);
                LogRetry(logger, issue.TicketId, failure.Message, issue.NextAttemptAt.Value);
            }
            else
            {
                issue.Status = issue.MayExist ? GitHubIssueStatus.Unconfirmed : GitHubIssueStatus.Failed;
                issue.NextAttemptAt = null;
                LogGaveUp(logger, issue.TicketId, failure.Code, failure.Message);
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>One minute, two, four and so on up to two hours, or later when GitHub asked for it.</summary>
    private static DateTimeOffset NextAttempt(int attempts, DateTimeOffset? requested, DateTimeOffset now)
    {
        var delay = FirstDelay * Math.Pow(2, Math.Clamp(attempts - 1, 0, 10));
        var next = now + (delay < MaxDelay ? delay : MaxDelay);
        var latest = now + MaxRequestedDelay;
        return requested is not { } wait || wait <= next ? next : wait < latest ? wait : latest;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No GitHub issue is sent: GitHub:Mode is {Mode}.")]
    private static partial void LogOff(ILogger logger, GitHubMode mode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not send the GitHub issues that wait.")]
    private static partial void LogFailed(ILogger logger, Exception error);

    [LoggerMessage(
        Level = LogLevel.Information, Message = "Ticket {TicketId} has the GitHub issue {Repository}#{Number}.")]
    private static partial void LogCreated(ILogger logger, Guid ticketId, string repository, int number);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The GitHub issue of ticket {TicketId} was not created: {Reason} Trying again at {NextAttemptAt:u}.")]
    private static partial void LogRetry(ILogger logger, Guid ticketId, string reason, DateTimeOffset nextAttemptAt);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The GitHub issue of ticket {TicketId} could not be created ({ErrorCode}): {Reason}")]
    private static partial void LogGaveUp(ILogger logger, Guid ticketId, string errorCode, string reason);
}
