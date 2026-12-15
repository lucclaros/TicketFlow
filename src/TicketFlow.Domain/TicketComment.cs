namespace TicketFlow.Domain;

/// <summary>Text written by a user on a ticket. For now, only the one that explains a status change.</summary>
public sealed class TicketComment
{
    public const int BodyMaxLength = 4000;

    private TicketComment()
    {
    }

    public Guid Id { get; private set; }

    public Guid TicketId { get; private set; }

    public Guid AuthorId { get; private set; }

    public string Body { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    internal static TicketComment Write(Guid ticketId, Guid authorId, string body, DateTimeOffset createdAt) =>
        new()
        {
            Id = Guid.CreateVersion7(createdAt),
            TicketId = ticketId,
            AuthorId = authorId,
            Body = body,
            CreatedAt = createdAt,
        };
}
