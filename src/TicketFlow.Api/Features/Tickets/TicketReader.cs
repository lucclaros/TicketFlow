using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Categories;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

/// <summary>Builds the ticket representations shared by the read and write endpoints.</summary>
public sealed class TicketReader(AppDbContext database)
{
    /// <summary>Returns the ticket as the user may see it, or null if it is not visible to them.</summary>
    public async Task<TicketResponse?> FindAsync(Guid id, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var found = await database.Tickets
            .AsNoTracking()
            .VisibleTo(user)
            .Where(t => t.Id == id)
            .Select(t => new
            {
                Ticket = t,
                t.Category,
                RequesterName = database.Users.Where(u => u.Id == t.RequesterId).Select(u => u.DisplayName).First(),
                AssigneeName = database.Users.Where(u => u.Id == t.AssigneeId).Select(u => u.DisplayName)
                    .FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (found is null)
        {
            return null;
        }

        var ticket = found.Ticket;
        var actor = user.ToActor();

        return new TicketResponse(
            ticket.Id,
            ticket.Number,
            ticket.Title,
            ticket.Description,
            ticket.Status,
            ticket.Priority,
            new CategoryResponse(found.Category.Id, found.Category.Name),
            found.RequesterName,
            found.AssigneeName,
            actor.IsSupportStaff ? ticket.AssigneeId : null,
            ticket.CreatedAt,
            ticket.UpdatedAt,
            ticket.Version,
            new TicketActionsResponse(
                ticket.CanTake(actor),
                ticket.CanReassign(actor),
                ticket.CanUnassign(actor),
                ticket.CanClassify(actor),
                ticket.CanComment(actor),
                [
                    .. ticket.TransitionsFor(actor)
                        .Select(t => new TicketTransitionResponse(t.Status, t.RequiresComment)),
                ]));
    }

    /// <summary>The conversation on a ticket. The caller must have checked that the ticket is visible.</summary>
    public Task<CommentResponse[]> CommentsAsync(Guid ticketId, CancellationToken cancellationToken) =>
        database.TicketComments
            .AsNoTracking()
            .Where(c => c.TicketId == ticketId)
            .OrderBy(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Select(c => new CommentResponse(
                c.Id,
                database.Users.Where(u => u.Id == c.AuthorId).Select(u => u.DisplayName).First(),
                database.Tickets.Any(t => t.Id == c.TicketId && t.RequesterId == c.AuthorId),
                c.Body,
                c.CreatedAt))
            .ToArrayAsync(cancellationToken);

    /// <summary>The history of a ticket. The caller must have checked that the ticket is visible.</summary>
    public async Task<TicketHistoryResponse[]> HistoryAsync(
        Guid ticketId, ClaimsPrincipal user, CancellationToken cancellationToken)
    {
        var isSupportStaff = user.ToActor().IsSupportStaff;
        var entries = await database.TicketHistory
            .AsNoTracking()
            .Where(h => h.TicketId == ticketId)
            // The rest only orders the entries written by one change: the status first, as the cause.
            .OrderBy(h => h.OccurredAt)
            .ThenBy(h => h.EventType == TicketEventType.StatusChanged ? 0 : 1)
            .ThenBy(h => h.EventType)
            .ThenBy(h => h.Id)
            .ToArrayAsync(cancellationToken);

        // Assignees are stored by id, because display names are not unique.
        var userIds = entries
            .SelectMany(h => h.EventType == TicketEventType.AssigneeChanged
                ? new[] { h.OldValue, h.NewValue }.OfType<string>().Select(Guid.Parse).Append(h.ActorId)
                : [h.ActorId])
            .Distinct()
            .ToArray();
        var names = await database.Users
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);

        var comments = await database.TicketComments
            .Where(c => c.TicketId == ticketId)
            .ToDictionaryAsync(c => c.Id, c => c.Body, cancellationToken);

        return
        [
            .. entries.Select(h => new TicketHistoryResponse(
                h.Id,
                h.EventType,
                names[h.ActorId],
                Display(h.EventType, h.OldValue),
                Display(h.EventType, h.NewValue),
                h.CommentId,
                h.CommentId is { } commentId ? comments[commentId] : null,
                h.OccurredAt,
                isSupportStaff ? h.RunId : null)),
        ];

        string? Display(TicketEventType type, string? value) =>
            type == TicketEventType.AssigneeChanged && value is not null ? names[Guid.Parse(value)] : value;
    }
}
