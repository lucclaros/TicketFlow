using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

/// <summary>
/// The internal notes of a ticket, for support staff only (AD-05). Writing one leaves the ticket, its version
/// and its history as they were, so a requester cannot even infer it. No access token reaches them, so AI runs
/// never read them.
/// </summary>
[ApiController]
[Route("api/tickets/{id:guid}/internal-notes")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalNotesController(AppDbContext database, TimeProvider clock) : ControllerBase
{
    /// <summary>Returns the ticket's internal notes, oldest first.</summary>
    [HttpGet]
    [ProducesResponseType<InternalNoteResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InternalNoteResponse[]>> List(Guid id, CancellationToken cancellationToken)
    {
        if (!await IsVisibleAsync(id, cancellationToken))
        {
            return this.TicketNotFound();
        }

        return await database.TicketInternalNotes
            .AsNoTracking()
            .Where(n => n.TicketId == id)
            .OrderBy(n => n.CreatedAt)
            .ThenBy(n => n.Id)
            .Select(n => new InternalNoteResponse(
                n.Id,
                database.Users.Where(u => u.Id == n.AuthorId).Select(u => u.DisplayName).FirstOrDefault(),
                n.Body,
                n.CreatedAt,
                n.RunId))
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>Adds an internal note.</summary>
    [HttpPost]
    [ProducesResponseType<InternalNoteResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InternalNoteResponse>> Create(
        Guid id, CreateInternalNoteRequest request, CancellationToken cancellationToken)
    {
        if (!await IsVisibleAsync(id, cancellationToken))
        {
            return this.TicketNotFound();
        }

        var note = TicketInternalNote.Write(id, User.ToActor(), request.Body!, clock.GetUtcNow());
        database.TicketInternalNotes.Add(note);
        await database.SaveChangesAsync(cancellationToken);

        var author = await database.Users
            .Where(u => u.Id == note.AuthorId)
            .Select(u => u.DisplayName)
            .SingleAsync(cancellationToken);
        return StatusCode(
            StatusCodes.Status201Created, new InternalNoteResponse(note.Id, author, note.Body, note.CreatedAt));
    }

    private Task<bool> IsVisibleAsync(Guid id, CancellationToken cancellationToken) =>
        database.Tickets.VisibleTo(User).AnyAsync(t => t.Id == id, cancellationToken);
}
