using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Api.Features.GitHubIssues;
using TicketFlow.Api.Features.Notifications;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Api.Features.SimilarTickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Category> Categories => Set<Category>();

    public DbSet<Ticket> Tickets => Set<Ticket>();

    public DbSet<TicketHistoryEntry> TicketHistory => Set<TicketHistoryEntry>();

    public DbSet<TicketComment> TicketComments => Set<TicketComment>();

    public DbSet<TicketInternalNote> TicketInternalNotes => Set<TicketInternalNote>();

    public DbSet<AccessToken> AccessTokens => Set<AccessToken>();

    public DbSet<AiRun> AiRuns => Set<AiRun>();

    public DbSet<AiRunStep> AiRunSteps => Set<AiRunStep>();

    public DbSet<LlmCall> LlmCalls => Set<LlmCall>();

    public DbSet<ActionProposal> ActionProposals => Set<ActionProposal>();

    public DbSet<KbDocument> KbDocuments => Set<KbDocument>();

    public DbSet<KbDocumentFile> KbDocumentFiles => Set<KbDocumentFile>();

    public DbSet<KbChunk> KbChunks => Set<KbChunk>();

    public DbSet<IngestionJob> IngestionJobs => Set<IngestionJob>();

    public DbSet<TicketEmbedding> TicketEmbeddings => Set<TicketEmbedding>();

    public DbSet<TicketEmbeddingJob> TicketEmbeddingJobs => Set<TicketEmbeddingJob>();

    public DbSet<GitHubIssue> GitHubIssues => Set<GitHubIssue>();

    public DbSet<GitHubDelivery> GitHubDeliveries => Set<GitHubDelivery>();

    public DbSet<EscalationNotification> EscalationNotifications => Set<EscalationNotification>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // Trigram matching for the title search. It is a trusted extension: the database owner can
        // create it without being a superuser.
        builder.HasPostgresExtension("pg_trgm");

        // pgvector, for the embeddings in the ai schema. It is not a trusted extension, so
        // scripts/setup-ai.sql creates it as a superuser, and the migration checks that it is there (AD-03).
        builder.HasPostgresExtension("vector");

        builder.Entity<ApplicationUser>(user =>
        {
            user.Property(u => u.DisplayName).HasMaxLength(ApplicationUser.DisplayNameMaxLength);

            // Identity only checks email uniqueness in code; the index makes it hold under concurrency.
            user.HasIndex(u => u.NormalizedEmail).HasDatabaseName("EmailIndex").IsUnique();
        });

        builder.Entity<IdentityRole<Guid>>().HasData(
            Role("0199b1a0-0000-7000-8000-000000000001", Domain.Roles.Administrator),
            Role("0199b1a0-0000-7000-8000-000000000002", Domain.Roles.SupportAgent),
            Role("0199b1a0-0000-7000-8000-000000000003", Domain.Roles.Requester));

        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    // Fixed values keep the seed data identical between migrations.
    private static IdentityRole<Guid> Role(string id, string name) => new()
    {
        Id = Guid.Parse(id),
        Name = name,
        NormalizedName = name.ToUpperInvariant(),
        ConcurrencyStamp = id,
    };
}
