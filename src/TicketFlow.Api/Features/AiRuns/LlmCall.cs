using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>
/// What one model call of a run cost: tokens, latency and money (AD-09). It holds no prompt and no answer,
/// so no ticket text and no secret.
/// </summary>
public sealed class LlmCall
{
    public const int ProviderMaxLength = 50;
    public const int ModelMaxLength = 100;
    public const int PurposeMaxLength = 100;
    public const int ErrorCodeMaxLength = 50;

    public Guid Id { get; init; }

    public Guid RunId { get; init; }

    /// <summary>The call's position in the run, from 0.</summary>
    public int Ordinal { get; init; }

    public required string Provider { get; init; }

    public required string Model { get; init; }

    /// <summary>What the call was for, such as <c>summary</c>.</summary>
    public required string Purpose { get; init; }

    public int InputTokens { get; init; }

    public int OutputTokens { get; init; }

    /// <summary>From the first attempt to the answer, retries included.</summary>
    public double LatencyMs { get; init; }

    public int Attempts { get; init; }

    /// <summary>In US dollars. Local models cost nothing.</summary>
    public decimal Cost { get; init; }

    /// <summary>
    /// Why the call failed, or null for one that answered. A failed call's tokens are those the provider
    /// reported, or 0.
    /// </summary>
    public string? ErrorCode { get; init; }
}

internal sealed class LlmCallConfiguration : IEntityTypeConfiguration<LlmCall>
{
    public void Configure(EntityTypeBuilder<LlmCall> builder)
    {
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_LlmCalls_Ordinal", "\"Ordinal\" >= 0");
            t.HasCheckConstraint("CK_LlmCalls_Provider", "btrim(\"Provider\") <> ''");
            t.HasCheckConstraint("CK_LlmCalls_Model", "btrim(\"Model\") <> ''");
            t.HasCheckConstraint("CK_LlmCalls_Purpose", "btrim(\"Purpose\") <> ''");
            t.HasCheckConstraint("CK_LlmCalls_Tokens", "\"InputTokens\" >= 0 AND \"OutputTokens\" >= 0");
            t.HasCheckConstraint("CK_LlmCalls_LatencyMs", "\"LatencyMs\" >= 0");
            t.HasCheckConstraint("CK_LlmCalls_Attempts", "\"Attempts\" >= 1");
            t.HasCheckConstraint("CK_LlmCalls_Cost", "\"Cost\" >= 0");
            t.HasCheckConstraint("CK_LlmCalls_ErrorCode", "btrim(\"ErrorCode\") <> ''");
        });

        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Provider).HasMaxLength(LlmCall.ProviderMaxLength);
        builder.Property(c => c.Model).HasMaxLength(LlmCall.ModelMaxLength);
        builder.Property(c => c.Purpose).HasMaxLength(LlmCall.PurposeMaxLength);
        // A short embedding costs less than a millionth of a dollar.
        builder.Property(c => c.Cost).HasPrecision(18, 10);
        builder.Property(c => c.ErrorCode).HasMaxLength(LlmCall.ErrorCodeMaxLength);

        builder.HasOne<AiRun>().WithMany().HasForeignKey(c => c.RunId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(c => new { c.RunId, c.Ordinal }).IsUnique();
    }
}
