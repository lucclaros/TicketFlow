using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Notifications;

/// <summary>
/// The message about an escalation, or the one that demo mode kept. <c>SentAt</c> is only there for one that the channel
/// confirmed, and <c>MayBeRepeated</c> says that an earlier attempt of that one may have arrived too.
/// </summary>
public sealed record EscalationNotificationResponse(
    [property: JsonConverter(typeof(EnumNameConverter<NotificationStatus>))] NotificationStatus Status,
    [property: JsonConverter(typeof(EnumNameConverter<NotificationChannel>))] NotificationChannel Channel,
    string Text,
    DateTimeOffset CreatedAt,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    string? ErrorCode,
    string? Error,
    DateTimeOffset? SentAt,
    bool MayBeRepeated);

/// <summary><c>Notification</c> is null when no escalation of the ticket was announced.</summary>
public sealed record TicketEscalationNotificationResponse(EscalationNotificationResponse? Notification);

/// <summary>How the news of a ticket's last escalation stand, for support staff. No access token reaches it.</summary>
[ApiController]
[Route("api/tickets/{id:guid}/escalation-notification")]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class EscalationNotificationsController(
    AppDbContext database, IOptions<NotificationOptions> options, TimeProvider clock) : ControllerBase
{
    /// <summary>The notification of the ticket's last escalation.</summary>
    [HttpGet]
    [ProducesResponseType<TicketEscalationNotificationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TicketEscalationNotificationResponse>> Get(
        Guid id, CancellationToken cancellationToken)
    {
        if (!await database.Tickets.VisibleTo(User).AnyAsync(t => t.Id == id, cancellationToken))
        {
            return this.TicketNotFound();
        }

        var last = await database.EscalationNotifications
            .AsNoTracking()
            .Where(n => n.TicketId == id)
            .OrderByDescending(n => n.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null)
        {
            return new TicketEscalationNotificationResponse(null);
        }

        if (last.Status == NotificationStatus.Queued && options.Value.Mode != NotificationMode.Live)
        {
            // Somebody turned them off, so the sender does not run and would not say this.
            if (last.IsTooOld(clock.GetUtcNow()))
            {
                last.GiveUp(NotificationErrors.Expired);
            }
            else
            {
                last.ErrorCode = NotificationErrors.Off;
                last.NextAttemptAt = null;
            }
        }

        return new TicketEscalationNotificationResponse(new EscalationNotificationResponse(
            last.Status,
            last.Channel,
            last.Text,
            last.CreatedAt,
            last.Attempts,
            last.NextAttemptAt,
            last.ErrorCode,
            last.ErrorCode is { } code ? NotificationErrors.Describe(code) : null,
            last.SentAt,
            last is { Status: NotificationStatus.Sent, UnclearAttempts: > 0 }));
    }
}
