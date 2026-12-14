namespace TicketFlow.Domain;

/// <summary>Stored as a number, so existing values must not be renumbered.</summary>
public enum TicketStatus : short
{
    Open = 1,
    InProgress = 2,
    WaitingForRequester = 3,
    Resolved = 4,
    Closed = 5,
}
