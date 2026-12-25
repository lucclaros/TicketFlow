using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.Categories;
using TicketFlow.Api.Features.SimilarTickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

[ApiController]
[Route("api/tickets")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TicketsController(
    AppDbContext database, TicketReader reader, TicketEmbeddingQueue embeddings, TimeProvider clock) : ControllerBase
{
    /// <summary>
    /// Returns one page of the tickets the user can see, most recently updated first unless another
    /// order is asked for.
    /// </summary>
    [AccessTokenScope(AccessTokenScopes.TicketsRead)]
    [HttpGet]
    [ProducesResponseType<TicketPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<TicketPageResponse> List(
        [FromQuery] TicketListQuery query, CancellationToken cancellationToken)
    {
        var matching = query.Filter(
            database.Tickets.VisibleTo(User), User.GetUserId(), clock.GetUtcNow());
        var totalCount = await matching.CountAsync(cancellationToken);

        var items = await query.Order(matching)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(t => new TicketSummaryResponse(
                t.Id,
                t.Number,
                t.Title,
                t.Status,
                t.Priority,
                t.Category.Name,
                database.Users.Where(u => u.Id == t.RequesterId).Select(u => u.DisplayName).First(),
                database.Users.Where(u => u.Id == t.AssigneeId).Select(u => u.DisplayName).FirstOrDefault(),
                t.CreatedAt,
                t.UpdatedAt))
            .ToArrayAsync(cancellationToken);

        return new TicketPageResponse(items, query.Page, query.PageSize, totalCount);
    }

    /// <summary>Returns a ticket. A ticket the user cannot see is reported as not found.</summary>
    [AccessTokenScope(AccessTokenScopes.TicketsRead)]
    [HttpGet("{id:guid}")]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var ticket = await reader.FindAsync(id, User, cancellationToken);

        return ticket is null ? this.TicketNotFound() : ticket;
    }

    /// <summary>Returns what happened to a ticket, oldest first.</summary>
    [AccessTokenScope(AccessTokenScopes.TicketsRead)]
    [HttpGet("{id:guid}/history")]
    [ProducesResponseType<TicketHistoryResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketHistoryResponse[]>> History(Guid id, CancellationToken cancellationToken)
    {
        if (!await database.Tickets.VisibleTo(User).AnyAsync(t => t.Id == id, cancellationToken))
        {
            return this.TicketNotFound();
        }

        return await reader.HistoryAsync(id, User, cancellationToken);
    }

    /// <summary>Returns the conversation on a ticket, oldest first.</summary>
    [AccessTokenScope(AccessTokenScopes.TicketsRead)]
    [HttpGet("{id:guid}/comments")]
    [ProducesResponseType<CommentResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CommentResponse[]>> Comments(Guid id, CancellationToken cancellationToken)
    {
        if (!await database.Tickets.VisibleTo(User).AnyAsync(t => t.Id == id, cancellationToken))
        {
            return this.TicketNotFound();
        }

        return await reader.CommentsAsync(id, cancellationToken);
    }

    /// <summary>Opens a ticket for the signed-in requester.</summary>
    [HttpPost]
    [Authorize(Roles = Roles.Requester)]
    [ProducesResponseType<TicketResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<TicketResponse>> Create(
        CreateTicketRequest request, CancellationToken cancellationToken)
    {
        var categoryId = request.CategoryId!.Value;
        if (!await database.Categories.AnyAsync(c => c.Id == categoryId && c.IsActive, cancellationToken))
        {
            ModelState.AddModelError(nameof(request.CategoryId), "Choose an available category.");
            return ValidationProblem(ModelState);
        }

        var userId = User.GetUserId();
        var now = clock.GetUtcNow();
        var ticket = Ticket.Open(
            userId, request.Title!, request.Description!, categoryId, request.Priority!.Value, now);

        // One SaveChanges is one transaction: the ticket is never stored without its creation entry,
        // nor without waiting for its embedding.
        database.Tickets.Add(ticket);
        database.TicketHistory.Add(TicketHistoryEntry.Created(ticket, userId));
        database.QueueEmbedding(ticket, now);
        await database.SaveChangesAsync(cancellationToken);
        embeddings.Notify();

        return CreatedAtAction(
            nameof(Get), new { id = ticket.Id }, await reader.FindAsync(ticket.Id, User, cancellationToken));
    }
}
