namespace TicketFlow.Domain;

/// <summary>Who is acting on a ticket. Each user has exactly one role.</summary>
public readonly record struct Actor(Guid Id, string Role)
{
    public bool IsAdministrator => Role == Roles.Administrator;

    public bool IsSupportStaff => Role is Roles.SupportAgent or Roles.Administrator;
}
