namespace TicketFlow.Domain;

/// <summary>Who can write on a ticket, and what writing does to it.</summary>
public sealed partial class Ticket
{
    public bool CanComment(Actor actor) => Status != TicketStatus.Closed && TakesPart(actor);

    /// <summary>
    /// Adds a comment. The requester answering a ticket that waits for them puts it back in progress;
    /// no other comment changes the status.
    /// </summary>
    /// <returns>The comment, with the history entry of the status change if there was one.</returns>
    public (TicketComment Comment, TicketHistoryEntry? Reactivation) AddComment(
        Actor actor, string body, DateTimeOffset now)
    {
        if (Status == TicketStatus.Closed)
        {
            throw Refused(TicketRuleError.InvalidState, "A closed ticket does not take new comments.");
        }

        if (!TakesPart(actor))
        {
            throw Refused(
                TicketRuleError.NotAllowed,
                "Only the requester, the assigned agent or an administrator can comment.");
        }

        var text = TicketText.Normalize(body);

        if (!TicketText.IsValid(text, TicketComment.BodyMaxLength))
        {
            throw Refused(
                TicketRuleError.InvalidComment,
                $"Write between 1 and {TicketComment.BodyMaxLength} characters.");
        }

        var at = Touch(now);
        var comment = TicketComment.Write(Id, actor.Id, text, at);

        if (Status != TicketStatus.WaitingForRequester || !IsRequestedBy(actor))
        {
            return (comment, null);
        }

        Status = TicketStatus.InProgress;

        return (comment, TicketHistoryEntry.Change(
            Id,
            actor.Id,
            TicketEventType.StatusChanged,
            TicketStatus.WaitingForRequester.ToString(),
            Status.ToString(),
            at,
            comment.Id));
    }

    private bool IsRequestedBy(Actor actor) => actor.Role == Roles.Requester && actor.Id == RequesterId;

    private bool TakesPart(Actor actor) =>
        IsRequestedBy(actor) || actor.IsAdministrator || (actor.IsSupportStaff && IsAssignedTo(actor));
}
