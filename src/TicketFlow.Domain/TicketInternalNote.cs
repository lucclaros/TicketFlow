namespace TicketFlow.Domain;

/// <summary>
/// What support staff write for each other on a ticket. It is not a comment with a flag, so that nothing that
/// serves requesters can return it, and it changes nothing in the ticket (AD-05).
/// </summary>
public sealed class TicketInternalNote
{
    public const int BodyMaxLength = 4000;

    private TicketInternalNote()
    {
    }

    public Guid Id { get; private set; }

    public Guid TicketId { get; private set; }

    public Guid AuthorId { get; private set; }

    public string Body { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The AI run whose proposal the author approved, when the text is the model's (R-016-1).</summary>
    public Guid? RunId { get; private set; }

    public TicketInternalNote SuggestedBy(Guid runId)
    {
        RunId = runId;
        return this;
    }

    /// <summary>Any support staff can write one, in any status: a closed ticket can still teach something.</summary>
    public static TicketInternalNote Write(Guid ticketId, Actor author, string body, DateTimeOffset now)
    {
        if (!author.IsSupportStaff)
        {
            throw new TicketRuleException(TicketRuleError.NotAllowed, "Only support staff can write internal notes.");
        }

        var text = TicketText.Normalize(body);

        if (!TicketText.IsValid(text, BodyMaxLength))
        {
            throw new ArgumentException($"Must have between 1 and {BodyMaxLength} characters.", nameof(body));
        }

        var createdAt = Ticket.Timestamp(now);

        return new()
        {
            Id = Guid.CreateVersion7(createdAt),
            TicketId = ticketId,
            AuthorId = author.Id,
            Body = text,
            CreatedAt = createdAt,
        };
    }
}
