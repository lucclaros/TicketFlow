using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Api.Features.SimilarTickets;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The ai schema through EF Core, with pgvector's EF Core package (AD-03, AD-10): vectors are stored and read
/// back, and cosine distance is translated to SQL. The API's own connection is used, as the owner of the
/// database.
/// </summary>
[Collection(nameof(KnowledgeBaseApiTests))]
public sealed class KnowledgeBaseStorageTests : IAsyncLifetime
{
    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString);
    private readonly List<Guid> _documents = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            // The files, chunks and jobs go with their documents.
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().KbDocuments
                .Where(d => _documents.Contains(d.Id))
                .ExecuteDeleteAsync(Token);
        }

        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Chunks_keep_their_vectors_and_are_ordered_by_cosine_distance()
    {
        var document = NewDocument();
        await SaveAsync(db =>
        {
            db.KbDocuments.Add(document);
            db.KbDocumentFiles.Add(new KbDocumentFile { DocumentId = document.Id, Content = "# Printers\n"u8.ToArray() });
            db.KbChunks.AddRange(Chunk(document.Id, 0, Axis(0)), Chunk(document.Id, 1, Axis(1)), Chunk(document.Id, 2, Axis(2)));
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var query = Axis(1, 1f).ToArray();
        query[0] = 0.1f;

        var ordinals = await db.KbChunks
            .Where(c => c.DocumentId == document.Id)
            .OrderBy(c => c.Embedding.CosineDistance(new Vector(query)))
            .Select(c => c.Ordinal)
            .ToListAsync(Token);
        Assert.Equal([1, 0, 2], ordinals);

        var stored = await db.KbChunks.SingleAsync(c => c.DocumentId == document.Id && c.Ordinal == 1, Token);
        Assert.Equal(Axis(1).ToArray(), stored.Embedding.ToArray());
        Assert.NotEqual(Guid.Empty, stored.Id);
    }

    [Fact]
    public async Task Audiences_statuses_and_kinds_are_stored_by_name_for_the_worker()
    {
        var document = NewDocument();
        await SaveAsync(db =>
        {
            db.KbDocuments.Add(document);
            db.IngestionJobs.Add(new IngestionJob
            {
                Id = Guid.CreateVersion7(),
                DocumentId = document.Id,
                Kind = IngestionJobKind.Ingest,
                Status = IngestionJobStatus.Queued,
                CreatedAt = DateTimeOffset.UtcNow,
            });
        });

        await using var dataSource = NpgsqlDataSource.Create(TestDatabase.ConnectionString);
        await using var command = dataSource.CreateCommand(
            """
            SELECT d."Audience" || ' ' || d."Status" || ' ' || j."Kind" || ' ' || j."Status"
            FROM ai."KbDocuments" d JOIN ai."IngestionJobs" j ON j."DocumentId" = d."Id"
            WHERE d."Id" = $1
            """);
        command.Parameters.AddWithValue(document.Id);

        Assert.Equal("Staff Pending Ingest Queued", await command.ExecuteScalarAsync(Token));
    }

    [Fact]
    public async Task A_byte_identical_file_is_stored_once()
    {
        var first = NewDocument();
        await SaveAsync(db => db.KbDocuments.Add(first));

        var copy = NewDocument(first.FileHash);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(db => db.KbDocuments.Add(copy)));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    [Fact]
    public async Task A_ticket_embedding_belongs_to_an_existing_ticket()
    {
        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        var ticket = await requester.OpenTicketAsync();

        await SaveAsync(db => db.TicketEmbeddings.Add(Embedding(ticket)));
        try
        {
            await using (var scope = _factory.Services.CreateAsyncScope())
            {
                var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().TicketEmbeddings
                    .SingleAsync(e => e.TicketId == ticket, Token);
                Assert.Equal(Axis(5).ToArray(), stored.Embedding.ToArray());
            }

            var error = await Assert.ThrowsAsync<DbUpdateException>(
                () => SaveAsync(db => db.TicketEmbeddings.Add(Embedding(Guid.CreateVersion7()))));
            Assert.Equal(
                PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
        }
        finally
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().TicketEmbeddings
                .Where(e => e.TicketId == ticket)
                .ExecuteDeleteAsync(Token);
        }
    }

    private static Vector Axis(int index, float value = 1f)
    {
        var values = new float[AiSchema.EmbeddingDimensions];
        values[index] = value;
        return new Vector(values);
    }

    private static KbChunk Chunk(Guid document, int ordinal, Vector embedding) => new()
    {
        DocumentId = document,
        Ordinal = ordinal,
        Text = $"Chunk {ordinal}",
        StartOffset = 0,
        EndOffset = 10,
        Embedding = embedding,
        Model = "nomic-embed-text",
    };

    private static TicketEmbedding Embedding(Guid ticket) => new()
    {
        TicketId = ticket,
        Embedding = Axis(5),
        Model = "nomic-embed-text",
        UpdatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Two_documents_never_share_a_text_and_documents_without_one_never_clash()
    {
        // The worker sets the hash of a document's normalized text when it ingests it (R-006-3).
        var hash = RandomNumberGenerator.GetBytes(32);
        var first = NewDocument();
        first.NormalizedHash = hash;
        first.Status = KbDocumentStatus.Ready;
        await SaveAsync(db => db.KbDocuments.AddRange(first, NewDocument(), NewDocument()));

        var same = NewDocument();
        same.NormalizedHash = hash;
        same.Status = KbDocumentStatus.Ready;
        Assert.Equal(
            (PostgresErrorCodes.UniqueViolation, "IX_KbDocuments_NormalizedHash"),
            await RefusedAsync(db => db.KbDocuments.Add(same)));
    }

    [Fact]
    public async Task A_document_has_at_most_one_open_job()
    {
        var document = NewDocument();
        await SaveAsync(db =>
        {
            db.KbDocuments.Add(document);
            db.IngestionJobs.AddRange(
                Job(document.Id, IngestionJobStatus.Succeeded),
                Job(document.Id, IngestionJobStatus.Failed),
                Job(document.Id, IngestionJobStatus.Queued));
        });

        // Two open jobs would let two workers replace the same chunks at once (R-006-3).
        foreach (var status in new[] { IngestionJobStatus.Queued, IngestionJobStatus.Running })
        {
            Assert.Equal(
                (PostgresErrorCodes.UniqueViolation, "IX_IngestionJobs_DocumentId_Open"),
                await RefusedAsync(db => db.IngestionJobs.Add(Job(document.Id, status))));
        }

        // Another document has its own open job.
        var other = NewDocument();
        await SaveAsync(db =>
        {
            db.KbDocuments.Add(other);
            db.IngestionJobs.Add(Job(other.Id, IngestionJobStatus.Running));
        });
    }

    [Fact]
    public async Task A_jobs_times_follow_its_status()
    {
        var document = NewDocument();
        await SaveAsync(db => db.KbDocuments.Add(document));
        var now = DateTimeOffset.UtcNow;

        // A check whose result is NULL passes, so each time is tested for NULL first. Each case keeps an end no
        // earlier than its start, which CK_IngestionJobs_FinishedAt checks.
        IngestionJob[] refused =
        [
            Times(Job(document.Id, IngestionJobStatus.Queued), startedAt: now, finishedAt: now),
            Times(Job(document.Id, IngestionJobStatus.Running), startedAt: null, finishedAt: null),
            Times(Job(document.Id, IngestionJobStatus.Succeeded), startedAt: now, finishedAt: null),
            Times(Job(document.Id, IngestionJobStatus.Failed), startedAt: now, finishedAt: null),
        ];
        foreach (var job in refused)
        {
            Assert.Equal(
                (PostgresErrorCodes.CheckViolation, "CK_IngestionJobs_Lifecycle"),
                await RefusedAsync(db => db.IngestionJobs.Add(job)));
        }

        // A job the worker put back in the queue keeps the start of its last attempt.
        await SaveAsync(db => db.IngestionJobs.Add(
            Times(Job(document.Id, IngestionJobStatus.Queued), startedAt: now, finishedAt: null)));
    }

    /// <summary>A job in the given status, with the times that status needs.</summary>
    private static IngestionJob Job(Guid documentId, IngestionJobStatus status)
    {
        var now = DateTimeOffset.UtcNow;
        var started = status is not IngestionJobStatus.Queued;
        return new IngestionJob
        {
            Id = Guid.CreateVersion7(),
            DocumentId = documentId,
            Kind = IngestionJobKind.Ingest,
            Status = status,
            Attempts = started ? 1 : 0,
            CreatedAt = now,
            StartedAt = started ? now : null,
            FinishedAt = status is IngestionJobStatus.Succeeded or IngestionJobStatus.Failed ? now : null,
        };
    }

    private static IngestionJob Times(IngestionJob job, DateTimeOffset? startedAt, DateTimeOffset? finishedAt)
    {
        job.StartedAt = startedAt;
        job.FinishedAt = finishedAt;
        return job;
    }

    private KbDocument NewDocument(byte[]? fileHash = null)
    {
        var document = new KbDocument
        {
            Id = Guid.CreateVersion7(),
            Title = "Printer guide",
            Audience = KbAudience.Staff,
            FileName = "printers.md",
            ContentType = "text/markdown",
            SizeBytes = 11,
            FileHash = fileHash ?? RandomNumberGenerator.GetBytes(32),
            Status = KbDocumentStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        _documents.Add(document.Id);
        return document;
    }

    private async Task SaveAsync(Action<AppDbContext> change)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        change(db);
        await db.SaveChangesAsync(Token);
    }

    private async Task<(string SqlState, string? Constraint)> RefusedAsync(Action<AppDbContext> change)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => SaveAsync(change));
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        return (postgres.SqlState, postgres.ConstraintName);
    }
}
