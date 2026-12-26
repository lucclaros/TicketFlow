namespace TicketFlow.Api.Infrastructure;

/// <summary>
/// Sends to another service what waits in a table, one at a time. The rows are stored in the transaction of what caused
/// them, so none is lost and nobody waits for that service.
/// </summary>
public abstract partial class OutboxSender(WakeSignal queue, TimeProvider clock, ILogger logger) : BackgroundService
{
    /// <summary>Also the shortest wait after a request without an answer, which may still be being carried out.</summary>
    private static readonly TimeSpan FirstDelay = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan MaxRequestedDelay = TimeSpan.FromHours(24);

    /// <summary>GitHub, Slack and Discord all ask for about a second between messages.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);

    protected TimeProvider Clock { get; } = clock;

    /// <summary>When the other service said to wait, for all of the rows.</summary>
    protected DateTimeOffset LimitedUntil { get; set; } = DateTimeOffset.MinValue;

    /// <summary>How often it looks for rows when nothing wakes it.</summary>
    protected abstract TimeSpan Poll { get; }

    /// <summary>Returns false when no row is due.</summary>
    protected abstract Task<bool> SendNextAsync(CancellationToken stoppingToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var sent = false;
            try
            {
                sent = Clock.GetUtcNow() >= LimitedUntil && await SendNextAsync(stoppingToken);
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
                await Task.Delay(Pause, Clock, stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
            else
            {
                await queue.WaitAsync(Poll, stoppingToken);
            }
        }
    }

    /// <summary>One minute, two, four and so on up to the maximum, or later when the other service asked for it.</summary>
    protected static DateTimeOffset NextAttempt(
        int attempts, TimeSpan maxDelay, DateTimeOffset? requested, DateTimeOffset now)
    {
        var delay = FirstDelay * Math.Pow(2, Math.Clamp(attempts - 1, 0, 10));
        var next = now + (delay < maxDelay ? delay : maxDelay);
        var latest = now + MaxRequestedDelay;
        return requested is not { } wait || wait <= next ? next : wait < latest ? wait : latest;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not send what waits.")]
    private static partial void LogFailed(ILogger logger, Exception error);
}
