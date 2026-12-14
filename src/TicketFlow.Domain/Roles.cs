namespace TicketFlow.Domain;

/// <summary>The roles a user can have. Each user has exactly one.</summary>
public static class Roles
{
    public const string Administrator = "Administrator";
    public const string SupportAgent = "SupportAgent";
    public const string Requester = "Requester";
}
