using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Api.Infrastructure;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.KnowledgeBase;

public sealed class KbSearchQuery
{
    public const int QueryMaxLength = 500;
    public const int MaxLimit = 20;

    /// <summary>What to look for, in plain words.</summary>
    [FromQuery(Name = "q"), Required, SearchTerm(QueryMaxLength)]
    public string? Query { get; init; }

    [FromQuery(Name = "limit"), Range(1, MaxLimit)]
    public int Limit { get; init; } = 8;
}

/// <summary>A passage of a document. <c>Similarity</c> goes from 0 to 1.</summary>
public sealed record KbSearchResultResponse(
    Guid ChunkId,
    Guid DocumentId,
    string DocumentTitle,
    [property: JsonConverter(typeof(EnumNameConverter<KbAudience>))] KbAudience Audience,
    string? Heading,
    int? Page,
    string Text,
    double Similarity);

public sealed record KbSearchResponse(IReadOnlyList<KbSearchResultResponse> Items);

/// <summary>
/// Searches the knowledge base by meaning (P3.1), for support staff. The AI service finds the passages; which
/// audiences it may read is decided here, from the user's role, and checked again on what it answers (AD-04).
/// </summary>
[ApiController]
[Route("api/kb/search")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class KbSearchController(
    AppDbContext database, AiServiceClient aiService, ILogger<KbSearchController> logger) : ControllerBase
{
    /// <summary>Leaves time to load the embedding model, which the first search waits for.</summary>
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(30);

    [HttpGet]
    [AccessTokenScope(AccessTokenScopes.KnowledgeBaseRead)]
    [EnableRateLimiting(RateLimitPolicies.KnowledgeBaseSearch)]
    [ProducesResponseType<KbSearchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<KbSearchResponse>> Search(
        [FromQuery] KbSearchQuery query, CancellationToken cancellationToken)
    {
        var audiences = AudiencesOf(User.ToActor());

        AiServicePassage[] found;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            limit.CancelAfter(TimeLimit);
            try
            {
                var answer = await aiService.SearchAsync(
                    new AiServiceSearchRequest(
                        TicketText.Normalize(query.Query), [.. audiences.Select(a => a.ToString())], query.Limit),
                    limit.Token);
                found = answer.Results
                    ?? throw new AiServiceException(AiRunErrors.InvalidAnswer, "The answer has no results.");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("A knowledge-base search took longer than {Seconds} s.", TimeLimit.TotalSeconds);
                return Failed(AiRunErrors.Unavailable);
            }
            catch (AiServiceException error)
            {
                if (error.Code != AiRunErrors.NotConfigured)
                {
                    logger.LogWarning("A knowledge-base search failed with {Code}: {Reason}", error.Code, error.Message);
                }

                return Failed(error.Code);
            }
        }

        // The title and the audience come from the database: a document deleted meanwhile, or one that this user
        // may not read, is left out whatever the AI service answered.
        var ids = found.Select(p => p.DocumentId).Distinct().ToArray();
        var documents = await database.KbDocuments
            .AsNoTracking()
            .Where(d => ids.Contains(d.Id) && audiences.Contains(d.Audience))
            .Select(d => new { d.Id, d.Title, d.Audience })
            .ToDictionaryAsync(d => d.Id, cancellationToken);

        return new KbSearchResponse(
        [
            .. found
                .Where(p => p.Text is not null && documents.ContainsKey(p.DocumentId))
                .Select(p => new KbSearchResultResponse(
                    p.ChunkId,
                    p.DocumentId,
                    documents[p.DocumentId].Title,
                    documents[p.DocumentId].Audience,
                    p.Heading,
                    p.Page,
                    p.Text!,
                    p.Similarity)),
        ]);
    }

    /// <summary>What a user may read: staff everything, anyone else only what is for everyone.</summary>
    public static KbAudience[] AudiencesOf(Actor actor) =>
        actor.IsSupportStaff ? [KbAudience.Staff, KbAudience.Everyone] : [KbAudience.Everyone];

    private ObjectResult Failed(string code) =>
        this.Coded(StatusCodes.Status503ServiceUnavailable, code, AiRunErrors.Describe(code));
}
