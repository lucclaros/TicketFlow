using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketFlow.Api.Data;
using TicketFlow.Api.Infrastructure;

namespace TicketFlow.Api.Features.Notifications;

/// <summary>Wakes the sender when an escalation is approved.</summary>
public sealed class NotificationQueue : WakeSignal;

/// <summary>
/// Announces the escalations, one at a time (AD-13). A webhook has neither an idempotency key nor a way to look for a
/// message, so after a lost answer there are two choices: maybe twice, or maybe never. A repeated message does less harm
/// than an urgent ticket that nobody hears of, so it is sent again, a few times at most, and the page says so.
/// </summary>
public sealed partial class NotificationSender(
    IServiceScopeFactory scopes,
    NotificationQueue queue,
    IOptions<NotificationOptions> options,
    TimeProvider clock,
    ILogger<NotificationSender> logger) : OutboxSender(queue, clock, logger)
{
    /// <summary>With the delays, about two hours.</summary>
    public const int MaxAttempts = 8;

    /// <summary>Also how many times the channel can have the message, at worst.</summary>
    public const int MaxUnclearAttempts = 3;

    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(20);

    /// <summary>
    /// One that a stopped process left half sent is taken again after this. It is much longer than the time limit, so
    /// that two processes never send the same one at once.
    /// </summary>
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan MaxDelay = TimeSpan.FromHours(1);

    protected override TimeSpan Poll => TimeSpan.FromSeconds(options.Value.PollSeconds);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (options.Value.Mode != NotificationMode.Live)
        {
            LogOff(logger, options.Value.Mode);
            return;
        }

        await base.ExecuteAsync(stoppingToken);
    }

    protected override async Task<bool> SendNextAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (await TakeAsync(database, stoppingToken) is not { } notification)
        {
            return false;
        }

        if (notification.Status != NotificationStatus.Queued)
        {
            LogGaveUp(logger, notification.TicketId, notification.ErrorCode!, "It was not tried again.");
            return true;
        }

        NotificationException? failure = null;
        try
        {
            // When the process stops in the middle, the row already says that it may have arrived.
            await scope.ServiceProvider.GetRequiredService<NotificationClient>()
                .SendAsync(notification.Text, stoppingToken);
        }
        catch (NotificationException error)
        {
            failure = error;
        }

        // Even while stopping: otherwise it would be sent again.
        using var storing = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await StoreAsync(database, notification, failure, storing.Token);
        return true;
    }

    /// <summary>
    /// The notification that has waited longest, if one is due. Another process never takes the same one. One that is
    /// not to be sent any more comes back given up.
    /// </summary>
    private async Task<EscalationNotification?> TakeAsync(AppDbContext database, CancellationToken cancellationToken)
    {
        var now = Clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var due = await database.EscalationNotifications
            .FromSql(
                $"""
                SELECT * FROM "EscalationNotifications" WHERE "Status" = 1 AND "NextAttemptAt" <= {now}
                ORDER BY "NextAttemptAt", "ProposalId" LIMIT 1 FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
        if (due is not [var notification])
        {
            return null;
        }

        if (notification.IsTooOld(now))
        {
            notification.GiveUp(NotificationErrors.Expired);
        }
        else if (notification.UnclearAttempts >= MaxUnclearAttempts || notification.Attempts >= MaxAttempts)
        {
            // The process stopped in the middle of the last one.
            notification.GiveUp(NotificationErrors.Unavailable);
        }
        else
        {
            notification.Channel = options.Value.Channel!.Value;
            notification.Attempts++;
            notification.UnclearAttempts++;
            notification.NextAttemptAt = now + Lease;
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return notification;
    }

    private async Task StoreAsync(
        AppDbContext database,
        EscalationNotification notification,
        NotificationException? failure,
        CancellationToken cancellationToken)
    {
        var now = Clock.GetUtcNow();
        var attempt = notification.Attempts;
        if (failure is not { MayHaveArrived: true })
        {
            // This one had a clear answer. Those that did not still count.
            notification.UnclearAttempts--;
        }

        if (failure is null)
        {
            notification.Status = NotificationStatus.Sent;
            notification.SentAt = now;
            notification.NextAttemptAt = null;
            notification.ErrorCode = null;
        }
        else
        {
            var next = NextAttempt(attempt, MaxDelay, failure.RetryAt, now);
            if (failure.Code == NotificationErrors.RateLimited)
            {
                LimitedUntil = next;
            }

            if (failure.CanRetry && attempt < MaxAttempts && notification.UnclearAttempts < MaxUnclearAttempts)
            {
                notification.ErrorCode = failure.Code;
                notification.NextAttemptAt = next;
            }
            else
            {
                notification.GiveUp(failure.Code);
            }
        }

        // Not when it took longer than its lease, and another process has it.
        var stored = await database.EscalationNotifications
            .Where(n => n.ProposalId == notification.ProposalId
                && n.Status == NotificationStatus.Queued
                && n.Attempts == attempt)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(n => n.Status, notification.Status)
                    .SetProperty(n => n.UnclearAttempts, notification.UnclearAttempts)
                    .SetProperty(n => n.NextAttemptAt, notification.NextAttemptAt)
                    .SetProperty(n => n.ErrorCode, notification.ErrorCode)
                    .SetProperty(n => n.SentAt, notification.SentAt),
                cancellationToken);
        if (stored == 0)
        {
            return;
        }

        if (failure is null)
        {
            LogSent(logger, notification.TicketId, notification.Channel);
        }
        else if (notification.NextAttemptAt is { } nextAttemptAt)
        {
            LogRetry(logger, notification.TicketId, failure.Message, nextAttemptAt);
        }
        else
        {
            LogGaveUp(logger, notification.TicketId, failure.Code, failure.Message);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No notification is sent: Notifications:Mode is {Mode}.")]
    private static partial void LogOff(ILogger logger, NotificationMode mode);

    [LoggerMessage(
        Level = LogLevel.Information, Message = "The escalation of ticket {TicketId} was announced on {Channel}.")]
    private static partial void LogSent(ILogger logger, Guid ticketId, NotificationChannel channel);

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The escalation of ticket {TicketId} was not announced: {Reason} Trying again at {NextAttemptAt:u}.")]
    private static partial void LogRetry(ILogger logger, Guid ticketId, string reason, DateTimeOffset nextAttemptAt);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "The escalation of ticket {TicketId} could not be announced ({ErrorCode}): {Reason}")]
    private static partial void LogGaveUp(ILogger logger, Guid ticketId, string errorCode, string reason);
}
