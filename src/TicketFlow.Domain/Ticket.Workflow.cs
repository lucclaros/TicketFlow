namespace TicketFlow.Domain;

/// <summary>A status the actor can move the ticket to, and whether they have to say why.</summary>
public readonly record struct TicketTransition(TicketStatus Status, bool RequiresComment);

/// <summary>What a status change produced, to be saved together with the ticket.</summary>
public sealed record StatusChange(IReadOnlyList<TicketHistoryEntry> History, TicketComment? Comment);

/// <summary>
/// The status workflow. Resolved → Open is not requested directly: it is what a reopening becomes
/// when the assignee can no longer work on tickets.
/// </summary>
public sealed partial class Ticket
{
    /// <summary>The transitions to offer to the actor.</summary>
    public IReadOnlyList<TicketTransition> TransitionsFor(Actor actor) =>
    [
        .. Enum.GetValues<TicketStatus>()
            .Where(to => IsTransition(Status, to) && MayMove(actor, to) && !LacksAssignee(to))
            .Select(to => new TicketTransition(to, NeedsComment(Status, to))),
    ];

    /// <param name="assigneeIsSupportStaff">
    /// Whether the current assignee still has a role that works on tickets. It matters when reopening.
    /// </param>
    public StatusChange ChangeStatus(
        Actor actor, TicketStatus to, string? comment, bool assigneeIsSupportStaff, DateTimeOffset now)
    {
        if (!IsTransition(Status, to))
        {
            throw Refused(TicketRuleError.InvalidState, $"A {Status} ticket cannot change to {to}.");
        }

        if (!MayMove(actor, to))
        {
            throw Refused(TicketRuleError.NotAllowed, "You cannot make this change on this ticket.");
        }

        if (LacksAssignee(to))
        {
            throw Refused(TicketRuleError.AssigneeRequired, "Assign the ticket before starting on it.");
        }

        var text = TicketText.Normalize(comment);

        if (NeedsComment(Status, to))
        {
            if (!TicketText.IsValid(text, TicketComment.BodyMaxLength))
            {
                throw Refused(
                    TicketRuleError.InvalidComment,
                    $"Write between 1 and {TicketComment.BodyMaxLength} characters.");
            }
        }
        else if (text.Length > 0)
        {
            // Refused rather than dropped, so that nobody believes their text was saved.
            throw Refused(TicketRuleError.InvalidComment, "This change does not take a comment.");
        }

        var from = Status;
        var at = Touch(now);
        var written = text.Length > 0 ? TicketComment.Write(Id, actor.Id, text, at) : null;
        var previousAssignee = AssigneeId;

        // Reopened work goes back to whoever had it, unless that person can no longer do it.
        var reopening = from == TicketStatus.Resolved && to == TicketStatus.InProgress;
        var loses = reopening && (AssigneeId is null || !assigneeIsSupportStaff);
        Status = loses ? TicketStatus.Open : to;

        if (Status == TicketStatus.Resolved)
        {
            ResolvedAt = at;
        }
        else if (reopening)
        {
            ResolvedAt = null;
        }

        List<TicketHistoryEntry> history =
        [
            TicketHistoryEntry.Change(
                Id, actor.Id, TicketEventType.StatusChanged, from.ToString(), Status.ToString(), at, written?.Id),
        ];

        if (loses && previousAssignee is { } previous)
        {
            AssigneeId = null;
            history.Add(Record(actor, TicketEventType.AssigneeChanged, previous.ToString(), null, at));
        }

        return new StatusChange(history, written);
    }

    private static bool IsTransition(TicketStatus from, TicketStatus to) => (from, to) switch
    {
        (TicketStatus.Open, TicketStatus.InProgress or TicketStatus.Closed) => true,
        (TicketStatus.InProgress, TicketStatus.WaitingForRequester or TicketStatus.Resolved) => true,
        (TicketStatus.WaitingForRequester, TicketStatus.InProgress or TicketStatus.Resolved) => true,
        (TicketStatus.Resolved, TicketStatus.InProgress or TicketStatus.Closed) => true,
        _ => false,
    };

    private static bool NeedsComment(TicketStatus from, TicketStatus to) =>
        to == TicketStatus.Resolved
        || (from == TicketStatus.Resolved && to == TicketStatus.InProgress)
        || (from == TicketStatus.Open && to == TicketStatus.Closed);

    private bool MayMove(Actor actor, TicketStatus to)
    {
        // Closing a ticket nobody worked on (duplicate, not a real request) is an administrative call.
        if (Status == TicketStatus.Open && to == TicketStatus.Closed)
        {
            return actor.IsAdministrator;
        }

        var works = actor.IsAdministrator || (actor.IsSupportStaff && IsAssignedTo(actor));

        // Once resolved, the person who asked can also reopen or close it.
        return works || (Status == TicketStatus.Resolved && actor.Role == Roles.Requester && actor.Id == RequesterId);
    }

    private bool LacksAssignee(TicketStatus to) =>
        Status == TicketStatus.Open && to == TicketStatus.InProgress && AssigneeId is null;
}
