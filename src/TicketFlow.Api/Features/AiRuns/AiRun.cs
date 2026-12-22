using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>What a run does. T-018 adds <c>Answer</c> and T-023 <c>Triage</c> (AD-11).</summary>
public enum AiRunKind
{
    /// <summary>Reads a ticket and its conversation, and summarizes them. T-019 adds the full analysis.</summary>
    Analyze = 1,
}

public enum AiRunStatus
{
    Queued = 1,
    Running = 2,
    Succeeded = 3,
    Failed = 4,
}

/// <summary>
/// One AI run, started by a staff member and executed by the AI service (AD-11). The dispatcher sends it
/// when there is room, with a delegated token of its user (AD-02), and stores its outcome: the result, the
/// trace and the model calls.
/// </summary>
public sealed class AiRun
{
    public const int ErrorCodeMaxLength = 50;
    public const int ErrorMaxLength = 500;

    public Guid Id { get; init; }

    public AiRunKind Kind { get; init; }

    public AiRunStatus Status { get; set; }

    /// <summary>The run's ticket. Runs without one, such as T-018's answers, come later.</summary>
    public Guid? TicketId { get; init; }

    /// <summary>The staff member who started the run. It acts as them (AD-02).</summary>
    public Guid RequestedById { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When the dispatcher sent it to the AI service.</summary>
    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>Why the run failed, as a stable code, such as <c>ai_unavailable</c> or <c>timeout</c>.</summary>
    public string? ErrorCode { get; set; }

    /// <summary>Why the run failed, for people. It never holds a secret or a model's text.</summary>
    public string? Error { get; set; }

    /// <summary>What a successful run produced, as a JSON object.</summary>
    public string? Result { get; set; }
}

internal sealed class AiRunConfiguration : IEntityTypeConfiguration<AiRun>
{
    public void Configure(EntityTypeBuilder<AiRun> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_AiRuns_Kind", "\"Kind\" IN (1)");
            t.HasCheckConstraint("CK_AiRuns_Status", "\"Status\" BETWEEN 1 AND 4");
            t.HasCheckConstraint("CK_AiRuns_Ticket", "\"Kind\" <> 1 OR \"TicketId\" IS NOT NULL");

            // Each status has the fields it needs, and no others. A check whose result is NULL passes, so an end
            // is tested for NULL before it is compared (R-007-2).
            t.HasCheckConstraint(
                "CK_AiRuns_Lifecycle",
                "(\"Status\" = 1 AND \"StartedAt\" IS NULL AND \"FinishedAt\" IS NULL AND \"Result\" IS NULL) OR "
                + "(\"Status\" = 2 AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NULL AND \"Result\" IS NULL) OR "
                + "(\"Status\" = 3 AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NOT NULL "
                + "AND \"FinishedAt\" >= \"StartedAt\" AND \"Result\" IS NOT NULL) OR "
                + "(\"Status\" = 4 AND \"FinishedAt\" IS NOT NULL AND \"Result\" IS NULL "
                + "AND (\"StartedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\"))");
            t.HasCheckConstraint(
                "CK_AiRuns_Error",
                "(\"Status\" = 4) = (\"ErrorCode\" IS NOT NULL AND btrim(\"ErrorCode\") <> '') "
                + "AND (\"Status\" = 4) = (\"Error\" IS NOT NULL AND btrim(\"Error\") <> '')");
        });

        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.ErrorCode).HasMaxLength(AiRun.ErrorCodeMaxLength);
        builder.Property(r => r.Error).HasMaxLength(AiRun.ErrorMaxLength);
        builder.Property(r => r.Result).HasColumnType("jsonb");

        builder.HasOne<Ticket>().WithMany().HasForeignKey(r => r.TicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.RequestedById)
            .OnDelete(DeleteBehavior.Restrict);

        // The dispatcher takes the oldest queued run, and a ticket's runs are listed newest first.
        builder.HasIndex(r => new { r.Status, r.CreatedAt });
        builder.HasIndex(r => new { r.TicketId, r.CreatedAt });
    }
}
