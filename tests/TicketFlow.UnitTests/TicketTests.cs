using TicketFlow.Domain;

namespace TicketFlow.UnitTests;

public sealed class TicketTests
{
    private static readonly Guid Requester = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 9, 30, 0, TimeSpan.FromHours(-3));

    private static Ticket Open(string title = "Printer", string description = "It is broken.") =>
        Ticket.Open(Requester, title, description, 1, TicketPriority.High, Now);

    [Fact]
    public void A_new_ticket_is_open_unassigned_and_dated_in_utc()
    {
        var ticket = Open();

        Assert.Equal(TicketStatus.Open, ticket.Status);
        Assert.Null(ticket.AssigneeId);
        Assert.Null(ticket.ResolvedAt);
        Assert.Equal(Now, ticket.CreatedAt);
        Assert.Equal(TimeSpan.Zero, ticket.CreatedAt.Offset);
        Assert.Equal(ticket.CreatedAt, ticket.UpdatedAt);
    }

    [Fact]
    public void Text_is_trimmed_before_its_length_is_checked()
    {
        var title = new string('a', Ticket.TitleMaxLength);
        var description = new string('b', Ticket.DescriptionMaxLength);

        var ticket = Open($"  {title}\t", $"\n{description}  ");

        Assert.Equal(title, ticket.Title);
        Assert.Equal(description, ticket.Description);
    }

    [Theory]
    [InlineData("", "text")]
    [InlineData("   ", "text")]
    [InlineData("title", " \n ")]
    [InlineData("nul\0", "text")]
    public void Blank_or_unstorable_text_is_rejected(string title, string description) =>
        Assert.Throws<ArgumentException>(() => Open(title, description));

    [Fact]
    public void Text_over_the_limit_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => Open(title: new string('a', Ticket.TitleMaxLength + 1)));
        Assert.Throws<ArgumentException>(
            () => Open(description: new string('a', Ticket.DescriptionMaxLength + 1)));
    }

    [Fact]
    public void An_unknown_priority_or_a_missing_requester_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => Ticket.Open(Requester, "t", "d", 1, (TicketPriority)9, Now));
        Assert.Throws<ArgumentException>(
            () => Ticket.Open(Guid.Empty, "t", "d", 1, TicketPriority.Low, Now));
    }

    [Fact]
    public void The_creation_entry_records_the_actor_and_the_moment_of_the_ticket()
    {
        var ticket = Open();

        var entry = TicketHistoryEntry.Created(ticket, Requester);

        Assert.Equal((ticket.Id, Requester, TicketEventType.Created), (entry.TicketId, entry.ActorId, entry.EventType));
        Assert.Equal(ticket.CreatedAt, entry.OccurredAt);
        Assert.Null(entry.OldValue);
        Assert.Equal("Open", entry.NewValue);
    }
}
