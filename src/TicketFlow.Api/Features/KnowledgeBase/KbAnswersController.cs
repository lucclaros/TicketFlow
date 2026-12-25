using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Api.Infrastructure;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.KnowledgeBase;

public sealed record AskKnowledgeBaseRequest(
    [Required, SearchTerm(AiRun.QuestionMaxLength)] string? Question);

/// <summary>
/// Asks the knowledge base a question (P3.2), for support staff. It queues an answer run, which has no ticket:
/// the client then reads the run until it is over, as with any other (AD-11).
/// </summary>
[ApiController]
[Route("api/kb/answers")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class KbAnswersController(
    AppDbContext database,
    AiRunQueue queue,
    IOptions<AiServiceOptions> aiService,
    TimeProvider clock) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.AiRuns)]
    [ProducesResponseType<AiRunStartedResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<AiRunStartedResponse>> Ask(
        AskKnowledgeBaseRequest request, CancellationToken cancellationToken)
    {
        if (!aiService.Value.IsConfigured)
        {
            return this.Coded(
                StatusCodes.Status503ServiceUnavailable,
                AiRunErrors.NotConfigured,
                AiRunErrors.Describe(AiRunErrors.NotConfigured));
        }

        var now = clock.GetUtcNow();
        var run = new AiRun
        {
            Id = Guid.CreateVersion7(now),
            Kind = AiRunKind.Answer,
            Status = AiRunStatus.Queued,
            Question = TicketText.Normalize(request.Question),
            RequestedById = User.GetUserId(),
            CreatedAt = now,
        };

        database.AiRuns.Add(run);
        await database.SaveChangesAsync(cancellationToken);
        queue.Notify();

        return AcceptedAtAction(
            nameof(AiRunsController.Get), "AiRuns", new { id = run.Id }, new AiRunStartedResponse(run.Id, run.Status));
    }
}
