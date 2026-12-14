namespace TicketFlow.Domain;

/// <summary>Stored as a number, so existing values must not be renumbered.</summary>
public enum TicketEventType : short
{
    Created = 1,
}

/// <summary>Something that happened to a ticket. Entries are only ever added.</summary>
public sealed class TicketHistoryEntry
{
    public const int ValueMaxLength = 100;

    private TicketHistoryEntry()
    {
    }

    public Guid Id { get; private set; }

    public Guid TicketId { get; private set; }

    public Guid ActorId { get; private set; }

    public TicketEventType EventType { get; private set; }

    public string? OldValue { get; private set; }

    public string? NewValue { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    public static TicketHistoryEntry Created(Ticket ticket, Guid actorId) => new()
    {
        Id = Guid.CreateVersion7(ticket.CreatedAt),
        TicketId = ticket.Id,
        ActorId = actorId,
        EventType = TicketEventType.Created,
        NewValue = ticket.Status.ToString(),
        OccurredAt = ticket.CreatedAt,
    };
}
