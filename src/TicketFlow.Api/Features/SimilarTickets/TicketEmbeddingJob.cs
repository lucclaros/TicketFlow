using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.SimilarTickets;

/// <summary>
/// A ticket that waits for its embedding. It is stored in the transaction that creates the ticket, so no ticket
/// is missed, and deleted in the one that stores the embedding.
/// </summary>
public sealed class TicketEmbeddingJob
{
    public Guid TicketId { get; init; }

    /// <summary>Times it was tried and the AI service could not embed this ticket's text.</summary>
    public int Attempts { get; init; }

    public DateTimeOffset NextAttemptAt { get; init; }
}

internal sealed class TicketEmbeddingJobConfiguration : IEntityTypeConfiguration<TicketEmbeddingJob>
{
    public void Configure(EntityTypeBuilder<TicketEmbeddingJob> builder)
    {
        builder.ToTable("TicketEmbeddingJobs", AiSchema.Name, t =>
            t.HasCheckConstraint("CK_TicketEmbeddingJobs_Attempts", "\"Attempts\" >= 0"));

        builder.HasKey(j => j.TicketId);
        builder.HasIndex(j => j.NextAttemptAt);

        builder.HasOne<Ticket>().WithOne().HasForeignKey<TicketEmbeddingJob>(j => j.TicketId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public static class TicketEmbeddingJobs
{
    /// <summary>Adds the job of a new ticket to the same <c>SaveChanges</c> as the ticket.</summary>
    public static void QueueEmbedding(this AppDbContext database, Ticket ticket, DateTimeOffset now) =>
        database.TicketEmbeddingJobs.Add(new TicketEmbeddingJob { TicketId = ticket.Id, NextAttemptAt = now });
}
