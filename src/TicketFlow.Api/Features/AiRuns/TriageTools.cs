using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>What the API gives the agent of a triage run to work with (AD-08).</summary>
public static class TriageTools
{
    public const int MaxAssignees = 10;

    private static readonly string[] SupportStaff =
    [
        "find_similar_tickets",
        "search_tickets",
        "get_ticket_details",
        "get_ticket_history",
        "search_knowledge_base",
        "classify_ticket",
        "assign_ticket",
        "update_ticket_status",
        "add_internal_note",
        "escalate_ticket",
    ];

    /// <summary>
    /// The tools that a role may use: the AI service registers no other. Agents and administrators have the same
    /// ones, and the one for GitHub only when the ticket can get an issue. What each may do with a ticket depends on the ticket, and the API says it with the ticket.
    /// </summary>
    public static string[] For(string role, bool gitHubIssue = false) =>
        role is Roles.SupportAgent or Roles.Administrator
            ? gitHubIssue ? [.. SupportStaff, "create_github_issue"] : SupportStaff
            : throw new ArgumentOutOfRangeException(nameof(role), role, "This role has no tools.");

    /// <summary>The person who started the run, and then the least busy of support staff.</summary>
    public static async Task<AiServiceAssignee[]> AssigneesAsync(
        AppDbContext database, Guid startedById, CancellationToken cancellationToken)
    {
        var staffRoles = database.Roles
            .Where(r => r.Name == Roles.SupportAgent || r.Name == Roles.Administrator)
            .Select(r => r.Id);
        var people = await database.UserRoles
            .Where(link => staffRoles.Contains(link.RoleId))
            .Select(link => new
            {
                link.UserId,
                Open = database.Tickets.Count(t => t.AssigneeId == link.UserId
                    && t.Status != TicketStatus.Resolved && t.Status != TicketStatus.Closed),
            })
            .OrderBy(p => p.UserId == startedById ? 0 : 1)
            .ThenBy(p => p.Open)
            .ThenBy(p => p.UserId)
            .Take(MaxAssignees)
            .ToArrayAsync(cancellationToken);

        return [.. people.Select(p => new AiServiceAssignee(p.UserId, p.Open, p.UserId == startedById))];
    }
}
