using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>The article made from a ticket, if there is one.</summary>
public sealed record TicketArticleDocument(
    Guid Id,
    string Title,
    [property: JsonConverter(typeof(EnumNameConverter<KbDocumentStatus>))] KbDocumentStatus Status);

/// <summary><c>CanPublish</c> says whether the signed-in user can publish the ticket as it is now.</summary>
public sealed record TicketArticleResponse(bool CanPublish, TicketArticleDocument? Document);

/// <summary>How many times the server replaced something of a kind.</summary>
public sealed record RedactionCountResponse(
    [property: JsonConverter(typeof(EnumNameConverter<RedactionKind>))] RedactionKind Kind, int Count);

public sealed record TicketArticleDraftResponse(
    string Title, string Body, IReadOnlyList<RedactionCountResponse> Replaced);

// Deliberately no audience: an article made from a ticket is for support staff only (AD-06).
public sealed record PublishTicketRequest(
    [TicketText(KbDocument.TitleMaxLength)] string? Title,
    [TicketText(PublishTicketRequest.BodyMaxLength)] string? Body)
{
    public const int BodyMaxLength = 20_000;
}

/// <summary>What still looks like personal data or a secret in the text that the person sent.</summary>
public sealed record RedactionFindingResponse(
    [property: JsonConverter(typeof(EnumNameConverter<RedactionKind>))] RedactionKind Kind, string Text);

/// <summary>
/// Turns a resolved or closed ticket into an article for support staff (AD-06, P4.4). The API prepares a draft
/// without the personal data and secrets that <see cref="Redactor"/> finds, a person edits it, and what they send is
/// checked again. No endpoint here has a token scope, so neither access tokens nor AI runs reach them.
/// </summary>
[ApiController]
[Route("api/tickets/{id:guid}/article")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TicketArticlesController(AppDbContext database, KbDocumentService documents) : ControllerBase
{
    /// <summary>The ticket's article, and whether the signed-in user can publish one.</summary>
    [HttpGet]
    [ProducesResponseType<TicketArticleResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketArticleResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } ticket)
        {
            return this.TicketNotFound();
        }

        var article = await ArticleAsync(id, cancellationToken);
        return new TicketArticleResponse(article is null && ticket.CanPublish(User.ToActor()), article);
    }

    /// <summary>
    /// A draft from the ticket's title, its description and the comment that resolved it. Internal notes and the rest
    /// of the conversation are never in it. Nothing is stored.
    /// </summary>
    [HttpGet("draft")]
    [ProducesResponseType<TicketArticleDraftResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TicketArticleDraftResponse>> Draft(Guid id, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } ticket)
        {
            return this.TicketNotFound();
        }

        if (await RefusalAsync(ticket, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        // The last time it was resolved. A ticket that was closed without work has the reason instead.
        var resolution = await database.TicketHistory
            .AsNoTracking()
            .Where(h => h.TicketId == id
                && h.EventType == TicketEventType.StatusChanged
                && h.CommentId != null
                && (h.NewValue == nameof(TicketStatus.Resolved) || h.NewValue == nameof(TicketStatus.Closed)))
            .OrderByDescending(h => h.OccurredAt)
            .ThenByDescending(h => h.Id)
            .Join(database.TicketComments, h => h.CommentId, c => c.Id, (_, c) => c.Body)
            .FirstOrDefaultAsync(cancellationToken);

        var people = await TicketPeople.OfAsync(database, ticket, cancellationToken);
        var title = Redactor.Redact(OneLine(ticket.Title), people);
        var problem = Redactor.Redact(LineBreaks(ticket.Description), people);
        var solution = Redactor.Redact(LineBreaks(resolution ?? string.Empty), people);

        return new TicketArticleDraftResponse(
            title.Text.Length <= KbDocument.TitleMaxLength ? title.Text : title.Text[..KbDocument.TitleMaxLength],
            $"## Problem\n\n{problem.Text}\n\n## Resolution\n\n{solution.Text}\n",
            [
                .. title.Findings.Concat(problem.Findings).Concat(solution.Findings)
                    .GroupBy(f => f.Kind)
                    .OrderBy(g => g.Key)
                    .Select(g => new RedactionCountResponse(g.Key, g.Count())),
            ]);
    }

    /// <summary>
    /// Publishes the text that a person read, for support staff only. A text that still looks like it has personal
    /// data or a secret is refused rather than changed, so that what is stored is what the person read.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<TicketArticleResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TicketArticleResponse>> Publish(
        Guid id, PublishTicketRequest request, CancellationToken cancellationToken)
    {
        if (await FindAsync(id, cancellationToken) is not { } ticket)
        {
            return this.TicketNotFound();
        }

        if (await RefusalAsync(ticket, cancellationToken) is { } refusal)
        {
            return refusal;
        }

        var title = TicketText.Normalize(request.Title);
        if (KbFiles.HasUnsafeCharacter(title))
        {
            ModelState.AddModelError(
                nameof(request.Title), "The title cannot have line breaks or control characters.");
            return ValidationProblem(ModelState);
        }

        var body = LineBreaks(TicketText.Normalize(request.Body));
        var people = await TicketPeople.OfAsync(database, ticket, cancellationToken);
        var findings = Redactor.Redact(title, people).Findings.Concat(Redactor.Redact(body, people).Findings)
            .Distinct()
            .Select(f => new RedactionFindingResponse(f.Kind, f.Text))
            .ToArray();
        if (findings.Length > 0)
        {
            return Problem(
                title: "The text still seems to have personal data or a secret.",
                statusCode: StatusCodes.Status400BadRequest,
                extensions: new Dictionary<string, object?>
                {
                    ["code"] = "kb_article_not_redacted",
                    ["findings"] = findings,
                });
        }

        var added = await documents.AddAsync(
            title,
            KbAudience.Staff,
            $"ticket-{ticket.Number}.md",
            KbFiles.Markdown,
            Encoding.UTF8.GetBytes($"# {title}\n\n{body}\n"),
            cancellationToken,
            ticket.Id);
        if (added.Document is not { } document)
        {
            return AlreadyThere(added.Existing, ticket.Id);
        }

        return CreatedAtAction(
            nameof(Get),
            new { id },
            new TicketArticleResponse(false, new TicketArticleDocument(document.Id, document.Title, document.Status)));
    }

    private Task<Ticket?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        database.Tickets.AsNoTracking().VisibleTo(User).SingleOrDefaultAsync(t => t.Id == id, cancellationToken);

    private Task<TicketArticleDocument?> ArticleAsync(Guid ticketId, CancellationToken cancellationToken) =>
        database.KbDocuments
            .AsNoTracking()
            .Where(d => d.SourceTicketId == ticketId)
            .Select(d => new TicketArticleDocument(d.Id, d.Title, d.Status))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>Why this user cannot publish this ticket now, or null when they can.</summary>
    private async Task<ObjectResult?> RefusalAsync(Ticket ticket, CancellationToken cancellationToken)
    {
        try
        {
            ticket.EnsurePublishable(User.ToActor());
        }
        catch (TicketRuleException refused)
        {
            return refused.Error == TicketRuleError.NotAllowed
                ? this.Coded(StatusCodes.Status403Forbidden, "action_not_allowed", refused.Message)
                : this.Coded(StatusCodes.Status409Conflict, "invalid_state", refused.Message);
        }

        return await ArticleAsync(ticket.Id, cancellationToken) is { } article
            ? AlreadyThere(new KbExistingDocument(article.Id, article.Title, ticket.Id), ticket.Id)
            : null;
    }

    private ObjectResult AlreadyThere(KbExistingDocument? existing, Guid ticketId)
    {
        var own = existing is null || existing.SourceTicketId == ticketId;
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = own ? "kb_ticket_published" : "kb_document_duplicate",
        };
        if (existing is not null)
        {
            extensions["documentId"] = existing.Id;
            extensions["documentTitle"] = existing.Title;
        }

        return Problem(
            title: own
                ? "This ticket is already in the knowledge base."
                : "The same text is already in the knowledge base.",
            statusCode: StatusCodes.Status409Conflict,
            extensions: extensions);
    }

    private static string LineBreaks(string text) => text.ReplaceLineEndings("\n");

    private static string OneLine(string text) =>
        string.Concat(text.Select(c => KbFiles.HasUnsafeCharacter(c.ToString()) ? ' ' : c)).Trim();
}
