using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pgvector;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>A piece of a document's text, with its embedding. The ingestion worker writes chunks (AD-10).</summary>
public sealed class KbChunk
{
    public const int HeadingMaxLength = 500;
    public const int ModelMaxLength = 100;

    /// <summary>The database generates it, so the worker inserts chunks without one.</summary>
    public Guid Id { get; init; }

    public Guid DocumentId { get; init; }

    /// <summary>The chunk's position in its document, from 0.</summary>
    public int Ordinal { get; init; }

    public required string Text { get; init; }

    /// <summary>The heading the chunk is under, for citations.</summary>
    public string? Heading { get; init; }

    /// <summary>The PDF page the chunk starts on, from 1.</summary>
    public int? Page { get; init; }

    /// <summary>Where the chunk starts in the document's normalized text, in characters.</summary>
    public int StartOffset { get; init; }

    /// <summary>Where the chunk ends in the document's normalized text, in characters, exclusive.</summary>
    public int EndOffset { get; init; }

    public required Vector Embedding { get; init; }

    /// <summary>The embedding model that produced <see cref="Embedding"/> (AD-10).</summary>
    public required string Model { get; init; }
}

internal sealed class KbChunkConfiguration : IEntityTypeConfiguration<KbChunk>
{
    public void Configure(EntityTypeBuilder<KbChunk> builder)
    {
        builder.ToTable("KbChunks", AiSchema.Name, t =>
        {
            t.HasCheckConstraint("CK_KbChunks_Ordinal", "\"Ordinal\" >= 0");
            t.HasCheckConstraint("CK_KbChunks_Text", "btrim(\"Text\") <> ''");
            t.HasCheckConstraint("CK_KbChunks_Page", "\"Page\" IS NULL OR \"Page\" >= 1");
            t.HasCheckConstraint("CK_KbChunks_Offsets", "\"StartOffset\" >= 0 AND \"EndOffset\" > \"StartOffset\"");
            t.HasCheckConstraint("CK_KbChunks_Model", "btrim(\"Model\") <> ''");
        });

        builder.Property(c => c.Id).HasDefaultValueSql("gen_random_uuid()");
        builder.Property(c => c.Heading).HasMaxLength(KbChunk.HeadingMaxLength);
        builder.Property(c => c.Embedding).HasColumnType(AiSchema.EmbeddingColumnType);
        builder.Property(c => c.Model).HasMaxLength(KbChunk.ModelMaxLength);

        builder.HasOne<KbDocument>().WithMany().HasForeignKey(c => c.DocumentId).OnDelete(DeleteBehavior.Cascade);

        // A document's chunks in order. No vector index yet: exact search first (AD-10).
        builder.HasIndex(c => new { c.DocumentId, c.Ordinal }).IsUnique();
    }
}
