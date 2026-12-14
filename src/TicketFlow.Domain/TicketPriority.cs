namespace TicketFlow.Domain;

/// <summary>Stored as a number that grows with urgency, so existing values must not be renumbered.</summary>
public enum TicketPriority : short
{
    Low = 1,
    Medium = 2,
    High = 3,
    Urgent = 4,
}
