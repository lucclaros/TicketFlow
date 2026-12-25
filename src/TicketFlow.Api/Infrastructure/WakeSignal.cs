using System.Threading.Channels;

namespace TicketFlow.Api.Infrastructure;

/// <summary>Wakes a background service when there is work, so the work does not wait for the next poll.</summary>
public abstract class WakeSignal
{
    // One pending signal is enough: the service takes all the work it can when it wakes.
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Notify() => _signal.Writer.TryWrite(true);

    /// <summary>Returns when there is work, when the time is up, or when the token is canceled.</summary>
    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        waiting.CancelAfter(timeout);

        try
        {
            await _signal.Reader.ReadAsync(waiting.Token);
        }
        catch (OperationCanceledException)
        {
            // Time is up, or the service is stopping: the caller tells the two apart.
        }
    }
}
