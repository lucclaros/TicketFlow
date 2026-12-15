using System.Security.Claims;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

public static class TicketVisibility
{
    /// <summary>
    /// The only definition of who can see which tickets. Everything that reads tickets starts here.
    /// Support staff see every ticket; anyone else sees only the tickets they requested.
    /// </summary>
    public static IQueryable<Ticket> VisibleTo(this IQueryable<Ticket> tickets, ClaimsPrincipal user)
    {
        if (user.IsInRole(Roles.SupportAgent) || user.IsInRole(Roles.Administrator))
        {
            return tickets;
        }

        var userId = user.GetUserId();
        return tickets.Where(t => t.RequesterId == userId);
    }

    public static Guid GetUserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public static Actor ToActor(this ClaimsPrincipal user) =>
        new(user.GetUserId(), user.FindFirstValue(ClaimTypes.Role) ?? string.Empty);
}
