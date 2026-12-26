using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Notifications;

/// <summary>Stored as a number.</summary>
public enum NotificationStatus
{
    /// <summary>Not confirmed yet. It is tried until it is, or until it makes no sense any more.</summary>
    Queued = 1,

    Sent = 2,

    /// <summary>It did not arrive, and is not tried again.</summary>
    Failed = 3,

    /// <summary>Demo mode: this is the message that would have been sent.</summary>
    Demo = 4,

    /// <summary>It is not tried again, and an attempt without a clear answer may have arrived.</summary>
    Unconfirmed = 5,
}

/// <summary>
/// The message about an approved escalation. It is stored in the transaction of the approval and sent afterwards, so
/// that no escalation goes unannounced and nobody waits for the channel.
/// </summary>
public sealed class EscalationNotification
{
    public const int TextMaxLength = 400;
    public const int ErrorCodeMaxLength = 50;

    /// <summary>Old news help nobody. A notification that could not be sent in this time is given up.</summary>
    public static readonly TimeSpan SentWithin = TimeSpan.FromHours(24);

    /// <summary>The key: an escalation is announced once.</summary>
    public Guid ProposalId { get; init; }

    public Guid TicketId { get; init; }

    /// <summary>Where the last attempt went, or where the next one goes.</summary>
    public NotificationChannel Channel { get; set; }

    public required string Text { get; init; }

    public NotificationStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public int Attempts { get; set; }

    /// <summary>
    /// How many attempts had no clear answer, so the message may be in the channel that many times. An attempt counts
    /// before it is sent, so that a process that stops in the middle leaves it said.
    /// </summary>
    public int UnclearAttempts { get; set; }

    /// <summary>When to try it (again). While it is being sent, when another process may take it.</summary>
    public DateTimeOffset? NextAttemptAt { get; set; }

    /// <summary>One of <see cref="NotificationErrors"/>: why the last attempt failed.</summary>
    public string? ErrorCode { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    /// <summary>
    /// The message for an escalation. It has only our own words: neither the reason, which a model wrote, nor the
    /// title, nor any name, because the channel may have readers who cannot see the ticket.
    /// </summary>
    public static EscalationNotification For(
        ActionProposal proposal, Ticket ticket, NotificationOptions options, DateTimeOffset now)
    {
        var text = $"Ticket {ticket.Number} was escalated in TicketFlow: its priority is now Urgent.";
        if (!string.IsNullOrEmpty(options.PublicUrl))
        {
            text += $"\n{new Uri(options.PublicUrl).AbsoluteUri.TrimEnd('/')}/tickets/{ticket.Id:D}";
        }

        var demo = options.Mode == NotificationMode.Demo;
        return new EscalationNotification
        {
            ProposalId = proposal.Id,
            TicketId = ticket.Id,
            Channel = options.Channel!.Value,
            Text = text,
            Status = demo ? NotificationStatus.Demo : NotificationStatus.Queued,
            CreatedAt = now,
            NextAttemptAt = demo ? null : now,
        };
    }

    public bool IsTooOld(DateTimeOffset now) => CreatedAt + SentWithin <= now;

    public void GiveUp(string errorCode)
    {
        Status = UnclearAttempts > 0 ? NotificationStatus.Unconfirmed : NotificationStatus.Failed;
        ErrorCode = errorCode;
        NextAttemptAt = null;
    }
}

internal sealed class EscalationNotificationConfiguration : IEntityTypeConfiguration<EscalationNotification>
{
    public void Configure(EntityTypeBuilder<EscalationNotification> builder)
    {
        builder.ToTable("EscalationNotifications", t =>
        {
            t.HasCheckConstraint("CK_EscalationNotifications_Status", "\"Status\" BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_EscalationNotifications_Channel", "\"Channel\" BETWEEN 1 AND 2");
            t.HasCheckConstraint(
                "CK_EscalationNotifications_Attempts", "\"UnclearAttempts\" >= 0 AND \"UnclearAttempts\" <= \"Attempts\"");
            // Only a message that the channel confirmed has a time, so a demo one can never look sent.
            t.HasCheckConstraint("CK_EscalationNotifications_SentAt", "(\"Status\" = 2) = (\"SentAt\" IS NOT NULL)");
            t.HasCheckConstraint(
                "CK_EscalationNotifications_NextAttemptAt", "(\"Status\" = 1) = (\"NextAttemptAt\" IS NOT NULL)");
        });

        builder.HasKey(n => n.ProposalId);
        builder.Property(n => n.ProposalId).ValueGeneratedNever();
        builder.Property(n => n.Text).HasMaxLength(EscalationNotification.TextMaxLength);
        builder.Property(n => n.ErrorCode).HasMaxLength(EscalationNotification.ErrorCodeMaxLength);
        builder.HasIndex(n => n.NextAttemptAt).HasFilter("\"Status\" = 1");
        builder.HasIndex(n => new { n.TicketId, n.CreatedAt });

        builder.HasOne<Ticket>().WithMany().HasForeignKey(n => n.TicketId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ActionProposal>().WithOne().HasForeignKey<EscalationNotification>(n => n.ProposalId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
