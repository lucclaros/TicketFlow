namespace TicketFlow.Domain;

public sealed partial class Ticket
{
    public const int TitleMaxLength = 150;
    public const int DescriptionMaxLength = 4000;

    private Ticket()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Human-readable identifier, assigned by the database when the ticket is saved.</summary>
    public int Number { get; private set; }

    public string Title { get; private set; } = null!;

    public string Description { get; private set; } = null!;

    public TicketStatus Status { get; private set; }

    public TicketPriority Priority { get; private set; }

    public int CategoryId { get; private set; }

    public Category Category { get; private set; } = null!;

    public Guid RequesterId { get; private set; }

    public Guid? AssigneeId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public DateTimeOffset? ResolvedAt { get; private set; }

    /// <summary>Row version, used to detect concurrent changes.</summary>
    public uint Version { get; private set; }

    /// <summary>Opens a new, unassigned ticket. Text is trimmed before it is checked.</summary>
    public static Ticket Open(
        Guid requesterId,
        string title,
        string description,
        int categoryId,
        TicketPriority priority,
        DateTimeOffset now)
    {
        if (requesterId == Guid.Empty)
        {
            throw new ArgumentException("A ticket needs a requester.", nameof(requesterId));
        }

        if (!Enum.IsDefined(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority));
        }

        var createdAt = Timestamp(now);

        return new Ticket
        {
            Id = Guid.CreateVersion7(createdAt),
            RequesterId = requesterId,
            Title = Required(title, TitleMaxLength, nameof(title)),
            Description = Required(description, DescriptionMaxLength, nameof(description)),
            CategoryId = categoryId,
            Priority = priority,
            Status = TicketStatus.Open,
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
        };
    }

    /// <summary>UTC, with the microsecond precision the database keeps.</summary>
    internal static DateTimeOffset Timestamp(DateTimeOffset value) =>
        new(value.UtcTicks - (value.UtcTicks % TimeSpan.TicksPerMicrosecond), TimeSpan.Zero);

    private static string Required(string value, int maxLength, string name)
    {
        var trimmed = TicketText.Normalize(value);

        return TicketText.IsValid(trimmed, maxLength)
            ? trimmed
            : throw new ArgumentException($"Must have between 1 and {maxLength} characters.", name);
    }
}
