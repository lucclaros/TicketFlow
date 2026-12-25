using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

/// <summary>Whose names a text about a ticket can have, for the <see cref="Redactor"/>.</summary>
internal static class TicketPeople
{
    /// <summary>Everybody who asked, worked, wrote or was assigned: the names that the text can have.</summary>
    public static async Task<RedactedPerson[]> OfAsync(
        AppDbContext database, Ticket ticket, CancellationToken cancellationToken)
    {
        var ids = new HashSet<Guid> { ticket.RequesterId };
        if (ticket.AssigneeId is { } assignee)
        {
            ids.Add(assignee);
        }

        ids.UnionWith(await database.TicketComments
            .Where(c => c.TicketId == ticket.Id).Select(c => c.AuthorId).Distinct().ToArrayAsync(cancellationToken));
        var history = await database.TicketHistory
            .Where(h => h.TicketId == ticket.Id)
            .Select(h => new { h.ActorId, h.EventType, h.OldValue, h.NewValue })
            .ToArrayAsync(cancellationToken);
        foreach (var entry in history)
        {
            ids.Add(entry.ActorId);
            if (entry.EventType == TicketEventType.AssigneeChanged)
            {
                foreach (var value in new[] { entry.OldValue, entry.NewValue })
                {
                    if (Guid.TryParse(value, out var person))
                    {
                        ids.Add(person);
                    }
                }
            }
        }

        var users = await database.Users
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.Email })
            .ToArrayAsync(cancellationToken);

        // The requester first: a first name that two people share is most likely theirs.
        return
        [
            .. users
                .OrderByDescending(u => u.Id == ticket.RequesterId)
                .ThenBy(u => u.Id)
                .Select(u => new RedactedPerson(u.DisplayName, u.Id == ticket.RequesterId, u.Email)),
        ];
    }

    /// <summary>
    /// Also anybody else whose whole name the texts have: the agent may have read another ticket. A name of one word
    /// is left out, because it can be any word.
    /// </summary>
    public static async Task<RedactedPerson[]> OfTextAsync(
        AppDbContext database, Ticket ticket, string text, CancellationToken cancellationToken)
    {
        var people = await OfAsync(database, ticket, cancellationToken);
        var lower = text.ToLowerInvariant();
        var named = await database.Users
            .Where(u => u.DisplayName.Contains(" ") && lower.Contains(u.DisplayName.ToLower()))
            .OrderBy(u => u.Id)
            .Select(u => new { u.DisplayName, u.Email })
            .ToArrayAsync(cancellationToken);
        return [.. people, .. named.Select(u => new RedactedPerson(u.DisplayName, IsRequester: false, u.Email))];
    }
}
