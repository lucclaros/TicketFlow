using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>What a run can propose to do on its ticket (AD-07). Stored as a number.</summary>
public enum ActionProposalKind
{
    Classify = 1,
    Assign = 2,
    Status = 3,
    InternalNote = 4,

    /// <summary>Raises the priority to Urgent and leaves the reason in an internal note.</summary>
    Escalate = 5,

    /// <summary>Sends the text to the configured GitHub repository as an issue (AD-13).</summary>
    GitHubIssue = 6,
}

public enum ActionProposalStatus
{
    Pending = 1,
    Executed = 2,
    Rejected = 3,

    /// <summary>Someone else changed the ticket after the run read it. Nothing was executed.</summary>
    Stale = 4,

    /// <summary>Nobody decided in time.</summary>
    Expired = 5,
}

/// <summary>
/// A change that a run suggests and only a person can make happen: approving it runs the ordinary operation as
/// that person, once, on the ticket as the run read it (AD-07).
/// </summary>
public sealed class ActionProposal
{
    public const int RationaleMaxLength = 1000;

    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    internal static readonly JsonSerializerOptions PayloadJson = new(JsonSerializerDefaults.Web);

    public Guid Id { get; init; }

    /// <summary>The run's ticket is the proposal's: it has none of its own to disagree with (R-001-1).</summary>
    public Guid RunId { get; init; }

    public int Ordinal { get; init; }

    public ActionProposalKind Kind { get; init; }

    /// <summary>An <see cref="ActionProposalPayload"/>, as JSON.</summary>
    public required string Payload { get; init; }

    /// <summary>The model's words on why.</summary>
    public required string Rationale { get; init; }

    public ActionProposalStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Who approved or rejected it.</summary>
    public Guid? DecidedById { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    /// <summary>Row version. Decisions already wait for each other: this is the second lock on the door.</summary>
    public uint Version { get; private set; }

    public ActionProposalPayload ReadPayload() =>
        JsonSerializer.Deserialize<ActionProposalPayload>(Payload, PayloadJson)!;
}

/// <summary>The values of a proposal, checked. Each kind has its own, and the rest are absent.</summary>
public sealed record ActionProposalPayload
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? CategoryId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Category { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(EnumNameConverter<TicketPriority>))]
    public TicketPriority? Priority { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? AssigneeId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? AssigneeName { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonConverter(typeof(EnumNameConverter<TicketStatus>))]
    public TicketStatus? Status { get; init; }

    /// <summary>The requester reads it, like any comment.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Comment { get; init; }

    /// <summary>An internal note, or the whole text of a GitHub issue as it will be sent.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Body { get; init; }

    /// <summary>Why to escalate.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; init; }

    /// <summary>A GitHub issue's title.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; init; }

    /// <summary>Where the issue goes. The configuration says it, not the model.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Repository { get; init; }

    /// <summary>The label that the issue gets.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Label { get; init; }

    /// <summary>Whether approving it sends nothing, because GitHub is in demo mode.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Demo { get; init; }

    /// <summary>The random value of the marker in the issue's text.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? MarkerId { get; init; }
}

internal sealed class ActionProposalConfiguration : IEntityTypeConfiguration<ActionProposal>
{
    public void Configure(EntityTypeBuilder<ActionProposal> builder)
    {
        builder.ToTable("ActionProposals", t =>
        {
            t.HasCheckConstraint("CK_ActionProposals_Kind", "\"Kind\" BETWEEN 1 AND 6");
            t.HasCheckConstraint("CK_ActionProposals_Status", "\"Status\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_ActionProposals_Rationale", "btrim(\"Rationale\") <> ''");
            t.HasCheckConstraint("CK_ActionProposals_ExpiresAt", "\"ExpiresAt\" > \"CreatedAt\"");
            // Only an approval or a rejection has someone behind it.
            t.HasCheckConstraint(
                "CK_ActionProposals_Decision",
                "(\"Status\" IN (2, 3)) = (\"DecidedById\" IS NOT NULL) "
                + "AND (\"Status\" IN (2, 3)) = (\"DecidedAt\" IS NOT NULL)");
        });

        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Payload).HasColumnType("jsonb");
        builder.Property(p => p.Rationale).HasMaxLength(ActionProposal.RationaleMaxLength);
        builder.Property(p => p.Version).IsRowVersion();
        builder.HasIndex(p => new { p.RunId, p.Ordinal }).IsUnique();

        builder.HasOne<AiRun>().WithMany().HasForeignKey(p => p.RunId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany().HasForeignKey(p => p.DecidedById)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
