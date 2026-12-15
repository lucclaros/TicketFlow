using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Categories;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Tickets;

[ApiController]
[Route("api/tickets")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TicketsController(AppDbContext database, TicketReader reader, TimeProvider clock)
    : ControllerBase
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = 1_000_000;

    /// <summary>Returns one page of the tickets the user can see, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<TicketPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<TicketPageResponse> List(
        CancellationToken cancellationToken,
        [FromQuery, Range(1, MaxPage)] int page = 1,
        [FromQuery, Range(1, MaxPageSize)] int pageSize = DefaultPageSize)
    {
        var visible = database.Tickets.VisibleTo(User);
        var totalCount = await visible.CountAsync(cancellationToken);

        var items = await visible
            // The id breaks ties, so a ticket cannot appear on two pages.
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new TicketSummaryResponse(
                t.Id,
                t.Number,
                t.Title,
                t.Status,
                t.Priority,
                t.Category.Name,
                database.Users.Where(u => u.Id == t.RequesterId).Select(u => u.DisplayName).First(),
                database.Users.Where(u => u.Id == t.AssigneeId).Select(u => u.DisplayName).FirstOrDefault(),
                t.CreatedAt))
            .ToArrayAsync(cancellationToken);

        return new TicketPageResponse(items, page, pageSize, totalCount);
    }

    /// <summary>Returns a ticket. A ticket the user cannot see is reported as not found.</summary>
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

        return await reader.HistoryAsync(id, cancellationToken);
    }

    /// <summary>Returns the conversation on a ticket, oldest first.</summary>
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
        var ticket = Ticket.Open(
            userId, request.Title!, request.Description!, categoryId, request.Priority!.Value, clock.GetUtcNow());

        // One SaveChanges is one transaction: the ticket is never stored without its creation entry.
        database.Tickets.Add(ticket);
        database.TicketHistory.Add(TicketHistoryEntry.Created(ticket, userId));
        await database.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(
            nameof(Get), new { id = ticket.Id }, await reader.FindAsync(ticket.Id, User, cancellationToken));
    }
}
