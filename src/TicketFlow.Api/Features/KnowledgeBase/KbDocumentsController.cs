using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>
/// The knowledge base's documents (P2.3). Support staff read them, and administrators add, delete and reindex
/// them. None of these endpoints has a token scope, so access tokens are refused. The ingestion worker turns each
/// queued job into chunks (P2.2).
/// </summary>
[ApiController]
[Route("api/kb/documents")]
[Authorize(Roles = Staff)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class KbDocumentsController(AppDbContext database, KbDocumentService documents) : ControllerBase
{
    public const int JobHistoryLimit = 20;

    /// <summary>Room for the form's other fields and boundaries, on top of the largest file.</summary>
    private const int FormOverheadBytes = 64 * 1024;

    private const string Staff = Roles.SupportAgent + "," + Roles.Administrator;

    /// <summary>
    /// Adds a document and queues its ingestion. A file whose bytes another document already has is refused
    /// with <c>409</c> (R-001-6).
    /// </summary>
    [HttpPost]
    [Authorize(Roles = Roles.Administrator)]
    [Consumes("multipart/form-data")]
    [KbUploadLimit(KbDocument.MaxFileBytes + FormOverheadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = KbDocument.MaxFileBytes + FormOverheadBytes)]
    [ProducesResponseType<KbDocumentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<KbDocumentResponse>> Upload(
        [FromForm] UploadKbDocumentRequest request, CancellationToken cancellationToken)
    {
        if (request.File is not { Length: > 0 } file)
        {
            return Invalid("file", "A file is required, and it cannot be empty.");
        }

        if (file.Length > KbDocument.MaxFileBytes)
        {
            return Invalid("file", KbUploadLimitAttribute.TooLarge);
        }

        if (KbFiles.Name(file.FileName) is not { } fileName)
        {
            return Invalid(
                "file",
                $"The file's name must have 1 to {KbDocument.FileNameMaxLength} characters, and no line breaks or control characters.");
        }

        var content = new byte[file.Length];
        await using (var stream = file.OpenReadStream())
        {
            await stream.ReadExactlyAsync(content, cancellationToken);
        }

        var type = KbFiles.Sniff(fileName, content);
        if (type.ContentType is null)
        {
            return Invalid("file", type.Error!);
        }

        var title = string.IsNullOrWhiteSpace(request.Title)
            ? Path.GetFileNameWithoutExtension(fileName).Trim()
            : request.Title.Trim();
        if (title.Length is 0 or > KbDocument.TitleMaxLength || KbFiles.HasUnsafeCharacter(title))
        {
            return Invalid("title", $"The title must have 1 to {KbDocument.TitleMaxLength} characters, and no line breaks or control characters.");
        }

        var audience = request.Audience is null
            ? KbAudience.Staff
            : Enum.Parse<KbAudience>(request.Audience, ignoreCase: true);

        var added = await documents.AddAsync(title, audience, fileName, type.ContentType, content, cancellationToken);
        if (added is not { Document: { } document, Job: { } job })
        {
            var extensions = new Dictionary<string, object?> { ["code"] = "kb_document_duplicate" };
            if (added.Existing is { } existing)
            {
                extensions["documentId"] = existing.Id;
                extensions["documentTitle"] = existing.Title;
            }

            return Problem(
                title: "The same file is already in the knowledge base.",
                statusCode: StatusCodes.Status409Conflict,
                extensions: extensions);
        }

        return CreatedAtAction(
            nameof(Get),
            new { id = document.Id },
            new KbDocumentResponse(
                document.Id,
                document.Title,
                document.Audience,
                document.FileName,
                document.ContentType,
                document.SizeBytes,
                document.Status,
                document.Error,
                document.CreatedAt,
                0,
                ToResponse(job),
                null));
    }

    /// <summary>One page of documents, newest first.</summary>
    [HttpGet]
    [ProducesResponseType<KbDocumentPageResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<KbDocumentPageResponse>> List(
        [FromQuery] KbDocumentListQuery query, CancellationToken cancellationToken)
    {
        var listed = database.KbDocuments.AsNoTracking();
        if (query.Status is not null)
        {
            var status = Enum.Parse<KbDocumentStatus>(query.Status, ignoreCase: true);
            listed = listed.Where(d => d.Status == status);
        }

        var totalCount = await listed.CountAsync(cancellationToken);
        var items = await Summaries(
                listed
                    .OrderByDescending(d => d.CreatedAt)
                    .ThenByDescending(d => d.Id)
                    .Skip((query.Page - 1) * query.PageSize)
                    .Take(query.PageSize))
            .ToArrayAsync(cancellationToken);

        return new KbDocumentPageResponse(items, query.Page, query.PageSize, totalCount);
    }

    /// <summary>A document, its latest jobs and its chunks, without the embeddings.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<KbDocumentDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<KbDocumentDetailResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var summary = await Summaries(database.KbDocuments.AsNoTracking().Where(d => d.Id == id))
            .SingleOrDefaultAsync(cancellationToken);
        if (summary is null)
        {
            return DocumentNotFound();
        }

        var jobs = await database.IngestionJobs
            .AsNoTracking()
            .Where(j => j.DocumentId == id)
            .OrderByDescending(j => j.CreatedAt)
            .ThenByDescending(j => j.Id)
            .Take(JobHistoryLimit)
            .Select(j => new KbIngestionJobResponse(
                j.Id, j.Kind, j.Status, j.Attempts, j.Error, j.CreatedAt, j.StartedAt, j.FinishedAt))
            .ToArrayAsync(cancellationToken);

        var chunks = await database.KbChunks
            .AsNoTracking()
            .Where(c => c.DocumentId == id)
            .OrderBy(c => c.Ordinal)
            .Select(c => new KbChunkResponse(c.Ordinal, c.Heading, c.Page, c.StartOffset, c.EndOffset, c.Model, c.Text))
            .ToArrayAsync(cancellationToken);

        return new KbDocumentDetailResponse(summary, jobs, chunks);
    }

    /// <summary>
    /// Deletes a document, with its file, chunks and jobs. An open job does not stop it: the worker stores nothing
    /// for a document that is gone.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = Roles.Administrator)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await database.KbDocuments.Where(d => d.Id == id).ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? DocumentNotFound() : NoContent();
    }

    /// <summary>
    /// Queues a reindex: the worker reads the stored file again and replaces the chunks. A document with a job
    /// that is still waiting or running answers <c>409</c> (R-006-3).
    /// </summary>
    [HttpPost("{id:guid}/reindex")]
    [Authorize(Roles = Roles.Administrator)]
    [ProducesResponseType<KbIngestionJobResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<KbIngestionJobResponse>> Reindex(Guid id, CancellationToken cancellationToken)
    {
        var (outcome, job) = await documents.ReindexAsync(id, cancellationToken);
        if (outcome == KbReindexOutcome.JobOpen)
        {
            return this.Coded(
                StatusCodes.Status409Conflict, "kb_job_open", "The document already has a job waiting or running.");
        }

        if (outcome == KbReindexOutcome.NotFound || job is null)
        {
            return DocumentNotFound();
        }

        return AcceptedAtAction(nameof(Get), new { id }, ToResponse(job));
    }

    private IQueryable<KbDocumentResponse> Summaries(IQueryable<KbDocument> source) =>
        source.Select(d => new KbDocumentResponse(
            d.Id,
            d.Title,
            d.Audience,
            d.FileName,
            d.ContentType,
            d.SizeBytes,
            d.Status,
            d.Error,
            d.CreatedAt,
            database.KbChunks.Count(c => c.DocumentId == d.Id),
            database.IngestionJobs
                .Where(j => j.DocumentId == d.Id)
                .OrderByDescending(j => j.CreatedAt)
                .ThenByDescending(j => j.Id)
                .Select(j => new KbIngestionJobResponse(
                    j.Id, j.Kind, j.Status, j.Attempts, j.Error, j.CreatedAt, j.StartedAt, j.FinishedAt))
                .FirstOrDefault(),
            database.Tickets
                .Where(t => t.Id == d.SourceTicketId)
                .Select(t => new KbSourceTicketResponse(t.Id, t.Number))
                .FirstOrDefault()));

    private static KbIngestionJobResponse ToResponse(IngestionJob job) => new(
        job.Id, job.Kind, job.Status, job.Attempts, job.Error, job.CreatedAt, job.StartedAt, job.FinishedAt);

    private ObjectResult DocumentNotFound() =>
        this.Coded(StatusCodes.Status404NotFound, "kb_document_not_found", "Document not found.");

    private ActionResult Invalid(string field, string message)
    {
        ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }
}
