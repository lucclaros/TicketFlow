namespace TicketFlow.Domain;

/// <summary>When a ticket can become an article of the knowledge base, and who decides it (AD-06).</summary>
public sealed partial class Ticket
{
    public bool IsFinished => Status is TicketStatus.Resolved or TicketStatus.Closed;

    public bool CanPublish(Actor actor) => IsFinished && MayPublish(actor);

    public void EnsurePublishable(Actor actor)
    {
        if (!MayPublish(actor))
        {
            throw Refused(
                TicketRuleError.NotAllowed, "Only the assigned agent or an administrator can publish this ticket.");
        }

        if (!IsFinished)
        {
            throw Refused(TicketRuleError.InvalidState, "Only a resolved or closed ticket can be published.");
        }
    }

    /// <summary>A GitHub issue leaves TicketFlow, so the one who sends it has the ticket (AD-13).</summary>
    public void EnsureReportable(Actor actor)
    {
        if (!MayPublish(actor))
        {
            throw Refused(
                TicketRuleError.NotAllowed,
                "Only the assigned agent or an administrator can create a GitHub issue for this ticket.");
        }

        if (Status == TicketStatus.Closed)
        {
            throw Refused(TicketRuleError.InvalidState, "A closed ticket cannot get a GitHub issue.");
        }
    }

    private bool MayPublish(Actor actor) =>
        actor.IsAdministrator || (actor.IsSupportStaff && IsAssignedTo(actor));
}
