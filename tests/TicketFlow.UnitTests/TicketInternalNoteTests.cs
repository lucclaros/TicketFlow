using TicketFlow.Domain;

namespace TicketFlow.UnitTests;

public sealed class TicketInternalNoteTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 9, 0, 0, TimeSpan.FromHours(-3));

    [Theory]
    [InlineData(Roles.SupportAgent)]
    [InlineData(Roles.Administrator)]
    public void Support_staff_write_trimmed_text_dated_in_utc(string role)
    {
        var ticket = Guid.NewGuid();
        var author = new Actor(Guid.NewGuid(), role);

        var note = TicketInternalNote.Write(ticket, author, "  Known fault.\n", Now.AddTicks(7));

        Assert.Equal((ticket, author.Id, "Known fault."), (note.TicketId, note.AuthorId, note.Body));
        Assert.Equal(Now, note.CreatedAt);
        Assert.Equal(TimeSpan.Zero, note.CreatedAt.Offset);
    }

    [Theory]
    [InlineData(Roles.Requester)]
    [InlineData("")]
    public void Nobody_else_writes_one(string role)
    {
        var refused = Assert.Throws<TicketRuleException>(
            () => TicketInternalNote.Write(Guid.NewGuid(), new Actor(Guid.NewGuid(), role), "Text", Now));

        Assert.Equal(TicketRuleError.NotAllowed, refused.Error);
    }

    [Fact]
    public void Text_has_the_limits_of_a_comment()
    {
        var author = new Actor(Guid.NewGuid(), Roles.SupportAgent);

        foreach (var body in new[] { " ", "nul\0", new string('a', TicketInternalNote.BodyMaxLength + 1) })
        {
            Assert.Throws<ArgumentException>(() => TicketInternalNote.Write(Guid.NewGuid(), author, body, Now));
        }
    }
}
