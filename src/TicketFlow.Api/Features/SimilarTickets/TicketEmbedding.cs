using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pgvector;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.SimilarTickets;

/// <summary>
/// A ticket's embedding. Only the API reads and writes it: the AI service embeds the text it is sent through
/// <c>POST /v1/embeddings</c>, and its role has no privilege on this table (AD-03, R-001-5).
/// </summary>
public sealed class TicketEmbedding
{
    public const int ModelMaxLength = 100;

    public Guid TicketId { get; init; }

    public required Vector Embedding { get; set; }

    /// <summary>The embedding model that produced <see cref="Embedding"/> (AD-10).</summary>
    public required string Model { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

internal sealed class TicketEmbeddingConfiguration : IEntityTypeConfiguration<TicketEmbedding>
{
    public void Configure(EntityTypeBuilder<TicketEmbedding> builder)
    {
        builder.ToTable("TicketEmbeddings", AiSchema.Name, t =>
            t.HasCheckConstraint("CK_TicketEmbeddings_Model", "btrim(\"Model\") <> ''"));

        builder.HasKey(e => e.TicketId);
        builder.Property(e => e.Embedding).HasColumnType(AiSchema.EmbeddingColumnType);
        builder.Property(e => e.Model).HasMaxLength(TicketEmbedding.ModelMaxLength);

        builder.HasOne<Ticket>().WithOne().HasForeignKey<TicketEmbedding>(e => e.TicketId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
