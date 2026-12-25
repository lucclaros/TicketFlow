using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>Who may retrieve a document (AD-06).</summary>
public enum KbAudience
{
    Staff,
    Everyone,
}

/// <summary>Where a document is in its ingestion. The ingestion worker sets it.</summary>
public enum KbDocumentStatus
{
    Pending,
    Ready,
    Failed,
}

/// <summary>
/// A knowledge-base document. The API creates it with its file. The ingestion worker splits it into chunks,
/// and records the outcome in <see cref="Status"/>, <see cref="NormalizedHash"/> and <see cref="Error"/>:
/// the only columns its role may update (AD-03, R-001-6).
/// </summary>
public sealed class KbDocument
{
    public const int TitleMaxLength = 200;
    public const int FileNameMaxLength = 255;
    public const int ContentTypeMaxLength = 100;
    public const int ErrorMaxLength = 1000;

    /// <summary>The largest file an upload may have: 5 MB (P2.3).</summary>
    public const int MaxFileBytes = 5 * 1024 * 1024;

    public Guid Id { get; init; }

    public required string Title { get; set; }

    public KbAudience Audience { get; set; }

    public required string FileName { get; init; }

    public required string ContentType { get; init; }

    public int SizeBytes { get; init; }

    /// <summary>SHA-256 of the uploaded bytes. A byte-identical upload is refused (AD-10).</summary>
    public required byte[] FileHash { get; init; }

    /// <summary>
    /// SHA-256 of the normalized text, set by the worker, which refuses a document whose text matches another
    /// one (AD-10).
    /// </summary>
    public byte[]? NormalizedHash { get; set; }

    public KbDocumentStatus Status { get; set; }

    /// <summary>Why ingestion failed.</summary>
    public string? Error { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// The ticket that support staff published as this document, if it comes from one (AD-06). A ticket has one such
    /// document at most, and only staff may retrieve it.
    /// </summary>
    public Guid? SourceTicketId { get; init; }
}

internal sealed class KbDocumentConfiguration : IEntityTypeConfiguration<KbDocument>
{
    public void Configure(EntityTypeBuilder<KbDocument> builder)
    {
        builder.ToTable("KbDocuments", AiSchema.Name, t =>
        {
            t.HasCheckConstraint("CK_KbDocuments_Title", "btrim(\"Title\") <> ''");
            t.HasCheckConstraint("CK_KbDocuments_Audience", "\"Audience\" IN ('Staff', 'Everyone')");
            t.HasCheckConstraint("CK_KbDocuments_FileName", "btrim(\"FileName\") <> ''");
            t.HasCheckConstraint("CK_KbDocuments_SizeBytes", $"\"SizeBytes\" BETWEEN 1 AND {KbDocument.MaxFileBytes}");
            t.HasCheckConstraint("CK_KbDocuments_FileHash", "octet_length(\"FileHash\") = 32");
            t.HasCheckConstraint(
                "CK_KbDocuments_NormalizedHash", "\"NormalizedHash\" IS NULL OR octet_length(\"NormalizedHash\") = 32");
            t.HasCheckConstraint("CK_KbDocuments_Status", "\"Status\" IN ('Pending', 'Ready', 'Failed')");
            t.HasCheckConstraint("CK_KbDocuments_SourceTicketId", "\"SourceTicketId\" IS NULL OR \"Audience\" = 'Staff'");
        });

        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Title).HasMaxLength(KbDocument.TitleMaxLength);
        builder.Property(d => d.FileName).HasMaxLength(KbDocument.FileNameMaxLength);
        builder.Property(d => d.ContentType).HasMaxLength(KbDocument.ContentTypeMaxLength);
        builder.Property(d => d.Error).HasMaxLength(KbDocument.ErrorMaxLength);

        // Names, not numbers: the worker, in Python, reads and writes these columns too.
        builder.Property(d => d.Audience).HasConversion<string>();
        builder.Property(d => d.Status).HasConversion<string>();

        builder.HasIndex(d => d.FileHash).IsUnique();

        // Two documents never share a text, even when two jobs check at once (R-006-3). A document has no hash
        // until it is ingested, and NULLs never clash.
        builder.HasIndex(d => d.NormalizedHash).IsUnique();

        // Also what stops a double click from publishing a ticket twice.
        builder.HasOne<Ticket>().WithMany().HasForeignKey(d => d.SourceTicketId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(d => d.SourceTicketId).IsUnique();
    }
}
