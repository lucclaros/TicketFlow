using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.KnowledgeBase;

public enum IngestionJobKind
{
    /// <summary>The first ingestion of an uploaded document.</summary>
    Ingest,

    /// <summary>Embeds a document again, for example after a change of embedding model (AD-10).</summary>
    Reindex,
}

public enum IngestionJobStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
}

/// <summary>
/// Work for the ingestion worker. The API queues a job; the worker claims it with
/// <c>FOR UPDATE SKIP LOCKED</c> and records how it went (P2.2).
/// </summary>
public sealed class IngestionJob
{
    public const int ErrorMaxLength = 1000;

    public Guid Id { get; init; }

    public Guid DocumentId { get; init; }

    public IngestionJobKind Kind { get; init; }

    public IngestionJobStatus Status { get; set; }

    public int Attempts { get; set; }

    public string? Error { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }
}

internal sealed class IngestionJobConfiguration : IEntityTypeConfiguration<IngestionJob>
{
    public void Configure(EntityTypeBuilder<IngestionJob> builder)
    {
        builder.ToTable("IngestionJobs", AiSchema.Name, t =>
        {
            t.HasCheckConstraint("CK_IngestionJobs_Kind", "\"Kind\" IN ('Ingest', 'Reindex')");
            t.HasCheckConstraint(
                "CK_IngestionJobs_Status", "\"Status\" IN ('Queued', 'Running', 'Succeeded', 'Failed')");
            t.HasCheckConstraint("CK_IngestionJobs_Attempts", "\"Attempts\" >= 0");
            t.HasCheckConstraint(
                "CK_IngestionJobs_FinishedAt",
                "\"FinishedAt\" IS NULL OR (\"StartedAt\" IS NOT NULL AND \"FinishedAt\" >= \"StartedAt\")");

            // A queued job may have started before: the worker puts it back when the model cannot be reached.
            t.HasCheckConstraint(
                "CK_IngestionJobs_Lifecycle",
                "(\"Status\" = 'Queued' AND \"FinishedAt\" IS NULL) OR "
                + "(\"Status\" = 'Running' AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NULL) OR "
                + "(\"Status\" IN ('Succeeded', 'Failed') AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NOT NULL)");
        });

        builder.Property(j => j.Id).ValueGeneratedNever();
        builder.Property(j => j.Error).HasMaxLength(IngestionJob.ErrorMaxLength);

        // Names, not numbers: the worker, in Python, reads and writes these columns too.
        builder.Property(j => j.Kind).HasConversion<string>();
        builder.Property(j => j.Status).HasConversion<string>();

        builder.HasOne<KbDocument>().WithMany().HasForeignKey(j => j.DocumentId).OnDelete(DeleteBehavior.Cascade);

        // The foreign key's index, for the delete that goes from a document to all its jobs, and at most one open
        // job per document, so that two workers never replace the same chunks at once (R-006-3).
        builder.HasIndex(j => j.DocumentId);
        builder.HasIndex(j => j.DocumentId, "IX_IngestionJobs_DocumentId_Open")
            .IsUnique()
            .HasFilter("\"Status\" IN ('Queued', 'Running')");
    }
}
