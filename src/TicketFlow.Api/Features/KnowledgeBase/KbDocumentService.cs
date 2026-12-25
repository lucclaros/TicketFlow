using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>A document that already has the same file, or that already comes from the same ticket.</summary>
public sealed record KbExistingDocument(Guid Id, string Title, Guid? SourceTicketId);

/// <summary>The document and its first job, or the document that is already there.</summary>
public sealed record KbAddResult(KbDocument? Document, IngestionJob? Job, KbExistingDocument? Existing);

public enum KbReindexOutcome
{
    Queued,
    NotFound,
    JobOpen,
}

/// <summary>
/// Adds documents and queues their jobs, for the API and for <c>demo seed</c>. The ingestion worker does the rest
/// (P2.2). A job's <c>CreatedAt</c> comes from this clock and its <c>StartedAt</c> from the database's, which agree
/// when both run on one machine.
/// </summary>
public sealed class KbDocumentService(AppDbContext database, TimeProvider clock)
{
    public const string FileHashIndex = "IX_KbDocuments_FileHash";
    public const string SourceTicketIndex = "IX_KbDocuments_SourceTicketId";
    public const string OpenJobIndex = "IX_IngestionJobs_DocumentId_Open";

    /// <summary>
    /// Stores the document, its file and its first job in one transaction. A file whose bytes another document
    /// already has is refused, and that document is returned instead (R-001-6). So is a second document of a ticket.
    /// </summary>
    public async Task<KbAddResult> AddAsync(
        string title,
        KbAudience audience,
        string fileName,
        string contentType,
        byte[] content,
        CancellationToken cancellationToken,
        Guid? sourceTicketId = null)
    {
        var hash = SHA256.HashData(content);
        if (await ExistingAsync(hash, sourceTicketId, cancellationToken) is { } existing)
        {
            return new KbAddResult(null, null, existing);
        }

        var now = clock.GetUtcNow();
        var document = new KbDocument
        {
            Id = Guid.CreateVersion7(now),
            Title = title,
            Audience = audience,
            FileName = fileName,
            ContentType = contentType,
            SizeBytes = content.Length,
            FileHash = hash,
            Status = KbDocumentStatus.Pending,
            CreatedAt = now,
            SourceTicketId = sourceTicketId,
        };
        var job = NewJob(document.Id, IngestionJobKind.Ingest, now);

        database.KbDocuments.Add(document);
        database.KbDocumentFiles.Add(new KbDocumentFile { DocumentId = document.Id, Content = content });
        database.IngestionJobs.Add(job);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            Violates(exception, PostgresErrorCodes.UniqueViolation, FileHashIndex)
            || Violates(exception, PostgresErrorCodes.UniqueViolation, SourceTicketIndex))
        {
            // The same bytes or ticket came in at the same moment, and the other request was stored first.
            database.ChangeTracker.Clear();
            return new KbAddResult(null, null, await ExistingAsync(hash, sourceTicketId, cancellationToken));
        }

        return new KbAddResult(document, job, null);
    }

    /// <summary>
    /// Queues a reindex job, unless the document is gone or still has an open job (R-006-3). When two requests come
    /// at once, the partial unique index on open jobs lets only one of them through.
    /// </summary>
    public async Task<(KbReindexOutcome Outcome, IngestionJob? Job)> ReindexAsync(
        Guid documentId, CancellationToken cancellationToken)
    {
        if (!await database.KbDocuments.AnyAsync(d => d.Id == documentId, cancellationToken))
        {
            return (KbReindexOutcome.NotFound, null);
        }

        var open = await database.IngestionJobs.AnyAsync(
            j => j.DocumentId == documentId
                && (j.Status == IngestionJobStatus.Queued || j.Status == IngestionJobStatus.Running),
            cancellationToken);
        if (open)
        {
            return (KbReindexOutcome.JobOpen, null);
        }

        var job = NewJob(documentId, IngestionJobKind.Reindex, clock.GetUtcNow());
        database.IngestionJobs.Add(job);
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (Violates(exception, PostgresErrorCodes.UniqueViolation, OpenJobIndex))
        {
            database.ChangeTracker.Clear();
            return (KbReindexOutcome.JobOpen, null);
        }
        catch (DbUpdateException exception) when (Violates(exception, PostgresErrorCodes.ForeignKeyViolation, null))
        {
            // Deleted after the check above.
            database.ChangeTracker.Clear();
            return (KbReindexOutcome.NotFound, null);
        }

        return (KbReindexOutcome.Queued, job);
    }

    /// <summary>The ticket's own document first, when both exist.</summary>
    private Task<KbExistingDocument?> ExistingAsync(
        byte[] hash, Guid? sourceTicketId, CancellationToken cancellationToken) =>
        database.KbDocuments
            .AsNoTracking()
            .Where(d => d.FileHash == hash || (sourceTicketId != null && d.SourceTicketId == sourceTicketId))
            .OrderBy(d => sourceTicketId != null && d.SourceTicketId == sourceTicketId ? 0 : 1)
            .Select(d => new KbExistingDocument(d.Id, d.Title, d.SourceTicketId))
            .FirstOrDefaultAsync(cancellationToken);

    private static IngestionJob NewJob(Guid documentId, IngestionJobKind kind, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(now),
        DocumentId = documentId,
        Kind = kind,
        Status = IngestionJobStatus.Queued,
        CreatedAt = now,
    };

    private static bool Violates(DbUpdateException exception, string sqlState, string? constraint) =>
        exception.InnerException is PostgresException postgres
        && postgres.SqlState == sqlState
        && (constraint is null || postgres.ConstraintName == constraint);
}
