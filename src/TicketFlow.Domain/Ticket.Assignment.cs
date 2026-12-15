namespace TicketFlow.Domain;

/// <summary>
/// Assignment and classification rules. The Can… members say what to offer; the operations check the
/// same conditions again and report why something is refused.
/// </summary>
public sealed partial class Ticket
{
    private bool AcceptsAssignment => Status is not (TicketStatus.Resolved or TicketStatus.Closed);

    private bool IsAssignedTo(Actor actor) => AssigneeId == actor.Id;

    // Administrators manage any ticket; agents their own and the unassigned ones.
    private bool MayManage(Actor actor) =>
        actor.IsAdministrator || (actor.IsSupportStaff && (AssigneeId is null || IsAssignedTo(actor)));

    public bool CanTake(Actor actor) => AcceptsAssignment && AssigneeId is null && actor.IsSupportStaff;

    /// <summary>Whether the actor can choose who works on the ticket.</summary>
    public bool CanReassign(Actor actor) =>
        AcceptsAssignment && (actor.IsAdministrator || (actor.IsSupportStaff && IsAssignedTo(actor)));

    public bool CanUnassign(Actor actor) =>
        Status == TicketStatus.Open && AssigneeId is not null && CanReassign(actor);

    public bool CanClassify(Actor actor) => Status != TicketStatus.Closed && MayManage(actor);

    /// <summary>Sets or removes the assignee. The status does not change.</summary>
    public TicketHistoryEntry Assign(Actor actor, Actor? assignee, DateTimeOffset now)
    {
        if (!AcceptsAssignment)
        {
            throw Refused(TicketRuleError.InvalidState, $"A {Status} ticket cannot be reassigned.");
        }

        if (!MayManage(actor))
        {
            throw Refused(TicketRuleError.NotAllowed, "This ticket is assigned to someone else.");
        }

        if (assignee is not { } target)
        {
            if (AssigneeId is null)
            {
                throw Refused(TicketRuleError.InvalidAssignee, "The ticket is already unassigned.");
            }

            if (Status != TicketStatus.Open)
            {
                throw Refused(TicketRuleError.InvalidState, "Only an open ticket can be left unassigned.");
            }
        }
        else if (!target.IsSupportStaff)
        {
            throw Refused(TicketRuleError.InvalidAssignee, "Choose a support agent or an administrator.");
        }
        else if (target.Id == AssigneeId)
        {
            throw Refused(TicketRuleError.InvalidAssignee, "The ticket is already assigned to this person.");
        }
        else if (AssigneeId is null && target.Id != actor.Id && !actor.IsAdministrator)
        {
            throw Refused(TicketRuleError.NotAllowed, "You can only take an unassigned ticket yourself.");
        }

        var previous = AssigneeId;
        AssigneeId = assignee?.Id;

        return Record(
            actor, TicketEventType.AssigneeChanged, previous?.ToString(), AssigneeId?.ToString(), Touch(now));
    }

    /// <summary>Changes category and priority. Returns one entry for each value that changed.</summary>
    public IReadOnlyList<TicketHistoryEntry> Classify(
        Actor actor, Category category, TicketPriority priority, DateTimeOffset now)
    {
        if (Status == TicketStatus.Closed)
        {
            throw Refused(TicketRuleError.InvalidState, "A closed ticket cannot be changed.");
        }

        if (!MayManage(actor))
        {
            throw Refused(TicketRuleError.NotAllowed, "This ticket is assigned to someone else.");
        }

        if (!Enum.IsDefined(priority))
        {
            throw new ArgumentOutOfRangeException(nameof(priority));
        }

        var categoryChanges = category.Id != CategoryId;

        // A ticket may keep a category that has been retired since, but cannot move into one.
        if (categoryChanges && !category.IsActive)
        {
            throw Refused(TicketRuleError.InvalidCategory, "Choose an available category.");
        }

        if (!categoryChanges && priority == Priority)
        {
            return [];
        }

        var at = Touch(now);
        List<TicketHistoryEntry> entries = [];

        if (categoryChanges)
        {
            entries.Add(Record(actor, TicketEventType.CategoryChanged, Category.Name, category.Name, at));
            CategoryId = category.Id;
            Category = category;
        }

        if (priority != Priority)
        {
            entries.Add(Record(
                actor, TicketEventType.PriorityChanged, Priority.ToString(), priority.ToString(), at));
            Priority = priority;
        }

        return entries;
    }

    private static TicketRuleException Refused(TicketRuleError error, string message) => new(error, message);

    private DateTimeOffset Touch(DateTimeOffset now)
    {
        var at = Timestamp(now);
        UpdatedAt = at > UpdatedAt ? at : UpdatedAt;
        return UpdatedAt;
    }

    private TicketHistoryEntry Record(
        Actor actor, TicketEventType type, string? oldValue, string? newValue, DateTimeOffset at) =>
        TicketHistoryEntry.Change(Id, actor.Id, type, oldValue, newValue, at);
}
