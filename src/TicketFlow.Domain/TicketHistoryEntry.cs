namespace TicketFlow.Domain;

/// <summary>Stored as a number, so existing values must not be renumbered.</summary>
public enum TicketEventType : short
{
    Created = 1,
    AssigneeChanged = 2,
    CategoryChanged = 3,
    PriorityChanged = 4,
    StatusChanged = 5,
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

    /// <summary>The comment that explains the change, when there is one.</summary>
    public Guid? CommentId { get; private set; }

    /// <summary>
    /// The AI run that suggested the change, when a person approved one. For support staff only: requesters
    /// see who made the change, and nothing else (AD-07).
    /// </summary>
    public Guid? RunId { get; private set; }

    public void SuggestedBy(Guid runId) => RunId = runId;

    internal static TicketHistoryEntry Change(
        Guid ticketId,
        Guid actorId,
        TicketEventType eventType,
        string? oldValue,
        string? newValue,
        DateTimeOffset occurredAt,
        Guid? commentId = null) => new()
        {
            Id = Guid.CreateVersion7(occurredAt),
            TicketId = ticketId,
            ActorId = actorId,
            EventType = eventType,
            OldValue = oldValue,
            NewValue = newValue,
            OccurredAt = occurredAt,
            CommentId = commentId,
        };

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
