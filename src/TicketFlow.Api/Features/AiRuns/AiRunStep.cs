using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>Who decided a step: code, or the model (AD-11). The UI shows the difference.</summary>
public enum AiRunStepKind
{
    /// <summary>Code: a read, a permission check, a validation.</summary>
    Deterministic = 1,

    /// <summary>A decision of the model.</summary>
    Model = 2,
}

/// <summary>One step of a run's trace, in order.</summary>
public sealed class AiRunStep
{
    public const int NameMaxLength = 100;
    public const int SummaryMaxLength = 1000;

    public Guid Id { get; init; }

    public Guid RunId { get; init; }

    /// <summary>The step's position in the trace, from 0.</summary>
    public int Ordinal { get; init; }

    public AiRunStepKind Kind { get; init; }

    /// <summary>What the step is, such as <c>read_ticket</c>.</summary>
    public required string Name { get; init; }

    /// <summary>What happened, for people. It never holds a secret.</summary>
    public required string Summary { get; init; }

    public double DurationMs { get; init; }
}

internal sealed class AiRunStepConfiguration : IEntityTypeConfiguration<AiRunStep>
{
    public void Configure(EntityTypeBuilder<AiRunStep> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_AiRunSteps_Ordinal", "\"Ordinal\" >= 0");
            t.HasCheckConstraint("CK_AiRunSteps_Kind", "\"Kind\" IN (1, 2)");
            t.HasCheckConstraint("CK_AiRunSteps_Name", "btrim(\"Name\") <> ''");
            t.HasCheckConstraint("CK_AiRunSteps_DurationMs", "\"DurationMs\" >= 0");
        });

        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.Name).HasMaxLength(AiRunStep.NameMaxLength);
        builder.Property(s => s.Summary).HasMaxLength(AiRunStep.SummaryMaxLength);

        builder.HasOne<AiRun>().WithMany().HasForeignKey(s => s.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(s => new { s.RunId, s.Ordinal }).IsUnique();
    }
}
