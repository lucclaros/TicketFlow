using TicketFlow.Api.Infrastructure;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>Wakes the dispatcher when a run is queued.</summary>
public sealed class AiRunQueue : WakeSignal;
