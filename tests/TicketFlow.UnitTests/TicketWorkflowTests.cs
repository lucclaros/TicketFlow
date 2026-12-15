using TicketFlow.Domain;

namespace TicketFlow.UnitTests;

public sealed class TicketWorkflowTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 9, 0, 0, TimeSpan.Zero);
    private static readonly Actor Owner = new(Guid.NewGuid(), Roles.Requester);
    private static readonly Actor Stranger = new(Guid.NewGuid(), Roles.Requester);
    private static readonly Actor Assigned = new(Guid.NewGuid(), Roles.SupportAgent);
    private static readonly Actor OtherAgent = new(Guid.NewGuid(), Roles.SupportAgent);
    private static readonly Actor Admin = new(Guid.NewGuid(), Roles.Administrator);

    private static readonly Dictionary<string, Actor> Actors = new()
    {
        ["owner"] = Owner,
        ["stranger"] = Stranger,
        ["assigned"] = Assigned,
        ["agent"] = OtherAgent,
        ["admin"] = Admin,
    };

    /// <summary>The agreed table: every transition that exists and who may request it.</summary>
    private static readonly Dictionary<(TicketStatus, TicketStatus), string[]> Allowed = new()
    {
        [(TicketStatus.Open, TicketStatus.InProgress)] = ["assigned", "admin"],
        [(TicketStatus.Open, TicketStatus.Closed)] = ["admin"],
        [(TicketStatus.InProgress, TicketStatus.WaitingForRequester)] = ["assigned", "admin"],
        [(TicketStatus.InProgress, TicketStatus.Resolved)] = ["assigned", "admin"],
        [(TicketStatus.WaitingForRequester, TicketStatus.InProgress)] = ["assigned", "admin"],
        [(TicketStatus.WaitingForRequester, TicketStatus.Resolved)] = ["assigned", "admin"],
        [(TicketStatus.Resolved, TicketStatus.InProgress)] = ["assigned", "admin", "owner"],
        [(TicketStatus.Resolved, TicketStatus.Closed)] = ["assigned", "admin", "owner"],
    };

    public static TheoryData<TicketStatus, TicketStatus, string> Matrix()
    {
        var data = new TheoryData<TicketStatus, TicketStatus, string>();
        foreach (var from in Enum.GetValues<TicketStatus>())
        {
            foreach (var to in Enum.GetValues<TicketStatus>())
            {
                foreach (var actor in Actors.Keys)
                {
                    data.Add(from, to, actor);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Only_the_agreed_transitions_are_possible(TicketStatus from, TicketStatus to, string who)
    {
        var ticket = TicketIn(from);
        var actor = Actors[who];
        var comment = Allowed.ContainsKey((from, to)) && NeedsComment(from, to) ? "Because." : null;

        void Change() => ticket.ChangeStatus(actor, to, comment, assigneeIsSupportStaff: true, Now);

        if (!Allowed.TryGetValue((from, to), out var actors))
        {
            Assert.Equal(TicketRuleError.InvalidState, Assert.Throws<TicketRuleException>(Change).Error);
        }
        else if (!actors.Contains(who))
        {
            Assert.Equal(TicketRuleError.NotAllowed, Assert.Throws<TicketRuleException>(Change).Error);
        }
        else
        {
            Assert.Contains(to, ticket.TransitionsFor(actor).Select(t => t.Status));
            Change();
            Assert.Equal(to, ticket.Status);
            return;
        }

        Assert.DoesNotContain(to, ticket.TransitionsFor(actor).Select(t => t.Status));
        Assert.Equal(from, ticket.Status);
    }

    [Theory]
    [InlineData(TicketStatus.InProgress, TicketStatus.Resolved)]
    [InlineData(TicketStatus.WaitingForRequester, TicketStatus.Resolved)]
    [InlineData(TicketStatus.Resolved, TicketStatus.InProgress)]
    [InlineData(TicketStatus.Open, TicketStatus.Closed)]
    public void Some_transitions_require_a_comment(TicketStatus from, TicketStatus to)
    {
        var ticket = TicketIn(from);

        foreach (var comment in new[] { null, "  ", new string('x', TicketComment.BodyMaxLength + 1) })
        {
            var refused = Assert.Throws<TicketRuleException>(
                () => ticket.ChangeStatus(Admin, to, comment, true, Now));
            Assert.Equal(TicketRuleError.InvalidComment, refused.Error);
        }

        var change = ticket.ChangeStatus(Admin, to, "  Done.  ", true, Now);

        Assert.Equal("Done.", change.Comment!.Body);
        Assert.Equal(change.Comment.Id, change.History[0].CommentId);
    }

    [Fact]
    public void A_comment_that_would_not_be_stored_is_refused()
    {
        var ticket = TicketIn(TicketStatus.InProgress);

        var refused = Assert.Throws<TicketRuleException>(
            () => ticket.ChangeStatus(Admin, TicketStatus.WaitingForRequester, "note", true, Now));

        Assert.Equal(TicketRuleError.InvalidComment, refused.Error);
    }

    [Fact]
    public void Starting_work_requires_an_assignee()
    {
        var ticket = New();

        var refused = Assert.Throws<TicketRuleException>(
            () => ticket.ChangeStatus(Admin, TicketStatus.InProgress, null, false, Now));

        Assert.Equal(TicketRuleError.AssigneeRequired, refused.Error);
        Assert.DoesNotContain(TicketStatus.InProgress, ticket.TransitionsFor(Admin).Select(t => t.Status));
    }

    [Fact]
    public void Reopening_keeps_a_valid_assignee_and_clears_the_resolution_date()
    {
        var ticket = TicketIn(TicketStatus.Resolved);
        Assert.NotNull(ticket.ResolvedAt);

        ticket.ChangeStatus(Owner, TicketStatus.InProgress, "Still broken.", true, Now);

        Assert.Equal((TicketStatus.InProgress, Assigned.Id), (ticket.Status, ticket.AssigneeId));
        Assert.Null(ticket.ResolvedAt);
    }

    [Fact]
    public void Reopening_without_a_valid_assignee_leaves_the_ticket_open_and_unassigned()
    {
        var ticket = TicketIn(TicketStatus.Resolved);

        var change = ticket.ChangeStatus(Owner, TicketStatus.InProgress, "Still broken.", false, Now);

        Assert.Equal(TicketStatus.Open, ticket.Status);
        Assert.Null(ticket.AssigneeId);
        Assert.Null(ticket.ResolvedAt);
        Assert.Equal(
            [TicketEventType.StatusChanged, TicketEventType.AssigneeChanged],
            change.History.Select(h => h.EventType));
        Assert.Equal(("Resolved", "Open"), (change.History[0].OldValue, change.History[0].NewValue));
    }

    [Theory]
    [InlineData(TicketStatus.Resolved)]
    [InlineData(TicketStatus.Closed)]
    public void Finished_tickets_cannot_be_reassigned(TicketStatus status)
    {
        var ticket = TicketIn(status);

        var refused = Assert.Throws<TicketRuleException>(() => ticket.Assign(Admin, OtherAgent, Now));

        Assert.Equal(TicketRuleError.InvalidState, refused.Error);
        Assert.False(ticket.CanReassign(Admin) || ticket.CanTake(Admin) || ticket.CanUnassign(Admin));
        Assert.Equal(status != TicketStatus.Closed, ticket.CanClassify(Admin));
    }

    private static bool NeedsComment(TicketStatus from, TicketStatus to) =>
        to == TicketStatus.Resolved
        || (from, to) is (TicketStatus.Resolved, TicketStatus.InProgress) or (TicketStatus.Open, TicketStatus.Closed);

    private static Ticket New() => Ticket.Open(Owner.Id, "Title", "Description", 1, TicketPriority.Low, Now);

    /// <summary>A ticket assigned to <see cref="Assigned"/>, taken to the status through real operations.</summary>
    private static Ticket TicketIn(TicketStatus status)
    {
        var ticket = New();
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
