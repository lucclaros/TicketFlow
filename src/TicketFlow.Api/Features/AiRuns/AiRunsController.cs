using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Api.Infrastructure;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// AI runs, for support staff only (AD-04). A run is queued here and sent by the dispatcher, so starting
/// one answers at once: the client then reads the run until it is over.
/// </summary>
[ApiController]
[Authorize(Roles = Staff)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AiRunsController(
    AppDbContext database,
    AiRunQueue queue,
    IOptions<AiServiceOptions> aiService,
    TimeProvider clock) : ControllerBase
{
    public const int HistoryLimit = 50;

    private const string Staff = Roles.SupportAgent + "," + Roles.Administrator;

    /// <summary>Queues a run on a ticket. The run acts as the signed-in user (AD-02).</summary>
    [HttpPost("api/tickets/{ticketId:guid}/ai/runs")]
    [EnableRateLimiting(RateLimitPolicies.AiRuns)]
    [ProducesResponseType<AiRunStartedResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AiRunStartedResponse>> Start(
        Guid ticketId, StartAiRunRequest request, CancellationToken cancellationToken)
    {
        if (!aiService.Value.IsConfigured)
        {
            return this.Coded(
                StatusCodes.Status503ServiceUnavailable,
                AiRunErrors.NotConfigured,
                AiRunErrors.Describe(AiRunErrors.NotConfigured));
        }

        if (!await database.Tickets.VisibleTo(User).AnyAsync(t => t.Id == ticketId, cancellationToken))
        {
            return this.TicketNotFound();
        }

        var now = clock.GetUtcNow();
        var run = new AiRun
        {
            Id = Guid.CreateVersion7(now),
            Kind = request.Kind!.Value,
            Status = AiRunStatus.Queued,
            TicketId = ticketId,
            RequestedById = User.GetUserId(),
            CreatedAt = now,
        };

        database.AiRuns.Add(run);
        await database.SaveChangesAsync(cancellationToken);
        queue.Notify();

        return AcceptedAtAction(nameof(Get), new { id = run.Id }, new AiRunStartedResponse(run.Id, run.Status));
    }

    /// <summary>
    /// Returns a run, with its trace, its proposals, its model calls and what they cost. A run without a ticket holds what a
    /// person asked, so only that person reads it.
    /// </summary>
    [HttpGet("api/ai/runs/{id:guid}")]
    [ProducesResponseType<AiRunResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AiRunResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var found = await VisibleRuns()
            .AsNoTracking()
            .Where(r => r.Id == id)
            .Select(r => new
            {
                Run = r,
                RequestedByName = database.Users.Where(u => u.Id == r.RequestedById).Select(u => u.DisplayName).First(),
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (found is null)
        {
            return this.Coded(StatusCodes.Status404NotFound, "ai_run_not_found", "AI run not found.");
        }

        var steps = await database.AiRunSteps
            .AsNoTracking()
            .Where(s => s.RunId == id)
            .OrderBy(s => s.Ordinal)
            .Select(s => new AiRunStepResponse(s.Ordinal, s.Kind, s.Name, s.Summary, s.DurationMs))
            .ToArrayAsync(cancellationToken);

        var calls = await database.LlmCalls
            .AsNoTracking()
            .Where(c => c.RunId == id)
            .OrderBy(c => c.Ordinal)
            .Select(c => new LlmCallResponse(
                c.Ordinal, c.Provider, c.Model, c.Purpose, c.InputTokens, c.OutputTokens, c.LatencyMs, c.Attempts, c.Cost,
                c.ErrorCode))
            .ToArrayAsync(cancellationToken);

        var run = found.Run;
        return new AiRunResponse(
            run.Id,
            run.Kind,
            run.Status,
            run.TicketId,
            run.Question,
            found.RequestedByName,
            run.CreatedAt,
            run.StartedAt,
            run.FinishedAt,
            run.ErrorCode,
            run.Error,
            run.Result is null ? null : JsonDocument.Parse(run.Result).RootElement.Clone(),
            steps,
            calls,
            new AiRunUsageResponse(
                calls.Length,
                calls.Count(c => c.ErrorCode is not null),
                calls.Sum(c => c.InputTokens),
                calls.Sum(c => c.OutputTokens),
                calls.Sum(c => c.Cost)),
            await ProposalReader.OfRunAsync(database, id, clock.GetUtcNow(), cancellationToken));
    }

    /// <summary>Returns a ticket's latest runs, newest first.</summary>
    [HttpGet("api/tickets/{ticketId:guid}/ai/runs")]
    [ProducesResponseType<AiRunSummaryResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AiRunSummaryResponse[]>> List(Guid ticketId, CancellationToken cancellationToken)
    {
        if (!await database.Tickets.VisibleTo(User).AnyAsync(t => t.Id == ticketId, cancellationToken))
        {
            return this.TicketNotFound();
        }

        return await LatestAsync(database.AiRuns.Where(r => r.TicketId == ticketId), cancellationToken);
    }

    /// <summary>
    /// Returns the latest runs of every ticket, whoever started them, and of the signed-in person's own questions,
    /// newest first.
    /// </summary>
    [HttpGet("api/ai/runs")]
    [ProducesResponseType<AiRunSummaryResponse[]>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<AiRunSummaryResponse[]> ListAll(CancellationToken cancellationToken) =>
        LatestAsync(VisibleRuns(), cancellationToken);

    /// <summary>A run without a ticket holds what a person asked, so only that person sees it.</summary>
    private IQueryable<AiRun> VisibleRuns()
    {
        var userId = User.GetUserId();
        var visibleTickets = database.Tickets.VisibleTo(User).Select(t => t.Id);
        return database.AiRuns.Where(
            r => r.TicketId == null ? r.RequestedById == userId : visibleTickets.Contains(r.TicketId.Value));
    }

    private Task<AiRunSummaryResponse[]> LatestAsync(IQueryable<AiRun> runs, CancellationToken cancellationToken) =>
        runs
            .AsNoTracking()
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Take(HistoryLimit)
            .Select(r => new AiRunSummaryResponse(
                r.Id,
                r.Kind,
                r.Status,
                database.Users.Where(u => u.Id == r.RequestedById).Select(u => u.DisplayName).First(),
                r.CreatedAt,
                r.FinishedAt,
                r.ErrorCode,
                r.TicketId,
                database.Tickets.Where(t => t.Id == r.TicketId).Select(t => (int?)t.Number).FirstOrDefault(),
                r.Question))
            .ToArrayAsync(cancellationToken);
}
