using TicketFlow.Domain;

namespace TicketFlow.UnitTests;

public sealed class TicketConversationTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Actor Owner = new(Guid.NewGuid(), Roles.Requester);
    private static readonly Actor Stranger = new(Guid.NewGuid(), Roles.Requester);
    private static readonly Actor Assigned = new(Guid.NewGuid(), Roles.SupportAgent);
    private static readonly Actor OtherAgent = new(Guid.NewGuid(), Roles.SupportAgent);
    private static readonly Actor Admin = new(Guid.NewGuid(), Roles.Administrator);

    [Fact]
    public void Only_the_requester_the_assigned_agent_and_administrators_can_comment()
    {
        var ticket = In(TicketStatus.InProgress);

        foreach (var actor in new[] { Owner, Assigned, Admin })
        {
            Assert.True(ticket.CanComment(actor));
            ticket.AddComment(actor, "Hello", Now);
        }

        foreach (var actor in new[] { Stranger, OtherAgent })
        {
            Assert.False(ticket.CanComment(actor));
            var refused = Assert.Throws<TicketRuleException>(() => ticket.AddComment(actor, "Hello", Now));
            Assert.Equal(TicketRuleError.NotAllowed, refused.Error);
        }
    }

    [Theory]
    [InlineData(TicketStatus.Open, "owner", TicketStatus.Open)]
    [InlineData(TicketStatus.InProgress, "owner", TicketStatus.InProgress)]
    [InlineData(TicketStatus.WaitingForRequester, "owner", TicketStatus.InProgress)]
    [InlineData(TicketStatus.WaitingForRequester, "assigned", TicketStatus.WaitingForRequester)]
    [InlineData(TicketStatus.WaitingForRequester, "admin", TicketStatus.WaitingForRequester)]
    [InlineData(TicketStatus.Resolved, "owner", TicketStatus.Resolved)]
    public void Only_the_requesters_answer_to_a_waiting_ticket_changes_the_status(
        TicketStatus from, string who, TicketStatus expected)
    {
        var ticket = In(from);
        var actor = who switch { "owner" => Owner, "assigned" => Assigned, _ => Admin };

        var (comment, reactivation) = ticket.AddComment(actor, "  An answer. ", Now);

        Assert.Equal("An answer.", comment.Body);
        Assert.Equal(expected, ticket.Status);
        Assert.Equal(from != expected, reactivation is not null);
        Assert.Equal(reactivation is null ? null : comment.Id, reactivation?.CommentId);
    }

    [Fact]
    public void A_closed_ticket_takes_no_comments_from_anyone()
    {
        var ticket = In(TicketStatus.Closed);

        foreach (var actor in new[] { Owner, Assigned, Admin })
        {
            Assert.False(ticket.CanComment(actor));
            var refused = Assert.Throws<TicketRuleException>(() => ticket.AddComment(actor, "Late", Now));
            Assert.Equal(TicketRuleError.InvalidState, refused.Error);
        }
    }

    [Fact]
    public void The_text_limit_applies_after_trimming()
    {
        var ticket = In(TicketStatus.Open);
        var longest = new string('a', TicketComment.BodyMaxLength);

        Assert.Equal(longest, ticket.AddComment(Owner, $"  {longest}  ", Now).Comment.Body);
        foreach (var body in new[] { "", " \n ", longest + "a", "nul\0" })
        {
            Assert.Throws<TicketRuleException>(() => ticket.AddComment(Owner, body, Now));
        }
    }

    private static Ticket In(TicketStatus status)
    {
        var ticket = Ticket.Open(Owner.Id, "Title", "Description", 1, TicketPriority.Low, Now);
        ticket.Assign(Admin, Assigned, Now);

        TicketStatus[] path = status switch
        {
            TicketStatus.Open => [],
            TicketStatus.InProgress => [TicketStatus.InProgress],
            TicketStatus.WaitingForRequester => [TicketStatus.InProgress, TicketStatus.WaitingForRequester],
            TicketStatus.Resolved => [TicketStatus.InProgress, TicketStatus.Resolved],
            _ => [TicketStatus.InProgress, TicketStatus.Resolved, TicketStatus.Closed],
        };

        foreach (var next in path)
        {
            ticket.ChangeStatus(Admin, next, next == TicketStatus.Resolved ? "Fixed." : null, true, Now);
        }

        return ticket;
    }
}
