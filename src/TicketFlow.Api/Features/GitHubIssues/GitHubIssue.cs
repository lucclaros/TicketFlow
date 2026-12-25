using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.GitHubIssues;

/// <summary>Stored as a number.</summary>
public enum GitHubIssueStatus
{
    /// <summary>Approved, and not on GitHub yet.</summary>
    Queued = 1,

    Created = 2,

    /// <summary>
    /// It is not on GitHub, and will not be tried again unless somebody approves another proposal.
    /// </summary>
    Failed = 3,

    /// <summary>Demo mode: this is the request that would have been sent.</summary>
    Demo = 4,

    /// <summary>
    /// The attempts are over, and one of them never got an answer: it may be on GitHub. A person has to look.
    /// </summary>
    Unconfirmed = 5,
}

/// <summary>
/// The GitHub issue of a ticket: one at most. It is stored in the transaction of the approval and sent afterwards, so
/// that no approved issue is lost and nobody waits for GitHub.
/// </summary>
public sealed class GitHubIssue
{
    public const int ErrorCodeMaxLength = 50;

    /// <summary>The key: a ticket has one issue.</summary>
    public Guid TicketId { get; init; }

    /// <summary>The approved proposal. It has who approved it, and why the model proposed it.</summary>
    public Guid ProposalId { get; set; }

    public required string Repository { get; set; }

    public required string Title { get; set; }

    /// <summary>The whole text, with the marker that finds it again.</summary>
    public required string Body { get; set; }

    public GitHubIssueStatus Status { get; set; }

    /// <summary>The random value of the marker in <see cref="Body"/>.</summary>
    public Guid MarkerId { get; set; }

    /// <summary>
    /// Whether a request to create it had no clear answer. It is stored before each request, so that a process that
    /// stops in the middle leaves it said.
    /// </summary>
    public bool MayExist { get; set; }

    /// <summary>
    /// The approval, or the first one while the issue may exist: the look-up starts here.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    public int Attempts { get; set; }

    /// <summary>When to try it (again). While it is being sent, when another process may take it.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>One of <see cref="GitHubErrors"/>: why the last attempt failed.</summary>
    public string? ErrorCode { get; set; }

    /// <summary>Its number in the repository.</summary>
    public int? Number { get; set; }

    public bool IsClosed { get; set; }

    /// <summary>GitHub's time of the last state that we know, so that late and repeated events change nothing.</summary>
    public DateTimeOffset? StateAt { get; set; }

    /// <summary>Whether a new proposal may take its place.</summary>
    public bool CanBeReplaced => Status is GitHubIssueStatus.Failed or GitHubIssueStatus.Demo or GitHubIssueStatus.Unconfirmed;
}

/// <summary>A delivery of the webhook that was handled. GitHub repeats the ID when it sends one again.</summary>
public sealed class GitHubDelivery
{
    /// <summary>GitHub keeps deliveries for days, not months.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromDays(30);

    public Guid Id { get; init; }

    public DateTimeOffset ReceivedAt { get; init; }
}

internal sealed class GitHubIssueConfiguration : IEntityTypeConfiguration<GitHubIssue>
{
    public void Configure(EntityTypeBuilder<GitHubIssue> builder)
    {
        builder.ToTable("GitHubIssues", t =>
        {
            t.HasCheckConstraint("CK_GitHubIssues_Status", "\"Status\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_GitHubIssues_Attempts", "\"Attempts\" >= 0");
            // Only a created issue has a number, so a demo one can never look real.
            t.HasCheckConstraint("CK_GitHubIssues_Number", "(\"Status\" = 2) = (\"Number\" IS NOT NULL)");
            t.HasCheckConstraint("CK_GitHubIssues_NextAttemptAt", "(\"Status\" = 1) = (\"NextAttemptAt\" IS NOT NULL)");
            t.HasCheckConstraint("CK_GitHubIssues_IsClosed", "NOT \"IsClosed\" OR \"Status\" = 2");
        });

        builder.HasKey(i => i.TicketId);
        builder.Property(i => i.Repository).HasMaxLength(GitHubOptions.RepositoryMaxLength);
        builder.Property(i => i.Title).HasMaxLength(GitHubIssueText.TitleMaxLength);
        builder.Property(i => i.Body).HasMaxLength(GitHubIssueText.BodyMaxLength);
        builder.Property(i => i.ErrorCode).HasMaxLength(GitHubIssue.ErrorCodeMaxLength);
        builder.Ignore(i => i.CanBeReplaced);
        builder.HasIndex(i => i.NextAttemptAt).HasFilter("\"Status\" = 1");
        builder.HasIndex(i => new { i.Repository, i.Number }).IsUnique();
        builder.HasIndex(i => i.ProposalId).IsUnique();

        builder.HasOne<Ticket>().WithOne().HasForeignKey<GitHubIssue>(i => i.TicketId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ActionProposal>().WithOne().HasForeignKey<GitHubIssue>(i => i.ProposalId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class GitHubDeliveryConfiguration : IEntityTypeConfiguration<GitHubDelivery>
{
    public void Configure(EntityTypeBuilder<GitHubDelivery> builder)
    {
        builder.ToTable("GitHubDeliveries");
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.HasIndex(d => d.ReceivedAt);
    }
}
