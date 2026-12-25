using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.SimilarTickets;

/// <summary>Without people's names: AI runs read it too (R-001-11). <c>Similarity</c> goes from 0 to 1.</summary>
public sealed record SimilarTicketResponse(
    Guid Id,
    int Number,
    string Title,
    [property: JsonConverter(typeof(EnumNameConverter<TicketStatus>))] TicketStatus Status,
    string CategoryName,
    double Similarity);

/// <summary><c>Ready</c> is false while the ticket waits for its embedding: there is nothing to compare yet.</summary>
public sealed record SimilarTicketsResponse(bool Ready, IReadOnlyList<SimilarTicketResponse> Items);

/// <summary>Finds tickets about the same thing as another one (P2.5), for support staff.</summary>
[ApiController]
[Route("api/tickets/{id:guid}/similar")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SimilarTicketsController(AppDbContext database, IOptions<TicketEmbeddingOptions> options)
    : ControllerBase
{
    public const int MaxLimit = 20;

    /// <summary>Returns the visible tickets that are similar enough, the most similar first.</summary>
    [HttpGet]
    [AccessTokenScope(AccessTokenScopes.TicketsRead)]
    [ProducesResponseType<SimilarTicketsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SimilarTicketsResponse>> List(
        Guid id, CancellationToken cancellationToken, [FromQuery, Range(1, MaxLimit)] int limit = 5)
    {
        var visible = database.Tickets.AsNoTracking().VisibleTo(User);
        if (!await visible.AnyAsync(t => t.Id == id, cancellationToken))
        {
            return this.TicketNotFound();
        }

        var own = await database.TicketEmbeddings
            .AsNoTracking()
            .SingleOrDefaultAsync(e => e.TicketId == id, cancellationToken);
        if (own is null)
        {
            return new SimilarTicketsResponse(false, []);
        }

        // Only vectors of the same model: two models' vectors have nothing in common. The comparison also leaves
        // out the NaN of a zero vector, which PostgreSQL sorts above every number.
        var maxDistance = 1 - options.Value.MinSimilarity;
        var found = await visible
            .Where(t => t.Id != id)
            .Join(
                database.TicketEmbeddings.Where(e => e.Model == own.Model),
                t => t.Id,
                e => e.TicketId,
                (t, e) => new { Ticket = t, Distance = e.Embedding.CosineDistance(own.Embedding) })
            .Where(f => f.Distance <= maxDistance)
            .OrderBy(f => f.Distance)
            .ThenBy(f => f.Ticket.Id)
            .Take(limit)
            .Select(f => new
            {
                f.Ticket.Id,
                f.Ticket.Number,
                f.Ticket.Title,
                f.Ticket.Status,
                CategoryName = f.Ticket.Category.Name,
                f.Distance,
            })
            .ToArrayAsync(cancellationToken);

        return new SimilarTicketsResponse(
            true,
            [
                .. found.Select(f => new SimilarTicketResponse(
                    f.Id, f.Number, f.Title, f.Status, f.CategoryName, Math.Round(Math.Clamp(1 - f.Distance, 0, 1), 4))),
            ]);
    }
}
