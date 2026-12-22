using System.Threading.Channels;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>Wakes the dispatcher when a run is queued, so the run does not wait for the next poll.</summary>
public sealed class AiRunQueue
{
    // One pending signal is enough: the dispatcher takes every run it has room for when it wakes.
    private readonly Channel<bool> _signal = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Notify() => _signal.Writer.TryWrite(true);

    /// <summary>Returns when a run is queued, when the time is up, or when the token is canceled.</summary>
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
            // Time is up, or the dispatcher is stopping: the caller tells the two apart.
        }
    }
}
