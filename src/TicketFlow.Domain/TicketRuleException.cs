namespace TicketFlow.Domain;

public enum TicketRuleError
{
    /// <summary>This actor may not do it on this ticket.</summary>
    NotAllowed,

    /// <summary>The ticket's status does not permit it.</summary>
    InvalidState,

    /// <summary>The ticket needs an assignee first.</summary>
    AssigneeRequired,

    InvalidAssignee,
    InvalidCategory,
    InvalidComment,
}

public sealed class TicketRuleException(TicketRuleError error, string message) : Exception(message)
{
    public TicketRuleError Error { get; } = error;
}
