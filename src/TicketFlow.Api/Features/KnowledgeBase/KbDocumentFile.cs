using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Data;

namespace TicketFlow.Api.Features.KnowledgeBase;

/// <summary>The uploaded file of a document. It has a table of its own, so a list of documents never loads it.</summary>
public sealed class KbDocumentFile
{
    public Guid DocumentId { get; init; }

    public required byte[] Content { get; init; }
}

internal sealed class KbDocumentFileConfiguration : IEntityTypeConfiguration<KbDocumentFile>
{
    public void Configure(EntityTypeBuilder<KbDocumentFile> builder)
    {
        builder.ToTable("KbDocumentFiles", AiSchema.Name, t => t.HasCheckConstraint(
            "CK_KbDocumentFiles_Content", $"octet_length(\"Content\") BETWEEN 1 AND {KbDocument.MaxFileBytes}"));

        builder.HasKey(f => f.DocumentId);
        builder.HasOne<KbDocument>().WithOne().HasForeignKey<KbDocumentFile>(f => f.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
