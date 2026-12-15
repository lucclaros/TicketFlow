using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.Dashboard;

public sealed record PriorityCountResponse(
    [property: JsonConverter(typeof(EnumNameConverter<TicketPriority>))] TicketPriority Priority,
    int Count);

public sealed record DashboardSummaryResponse(
    // Status Open.
    int Open,
    // Status Open with no assignee.
    int Unassigned,
    // Status InProgress.
    int InProgress,
    // Resolution date within the last seven days, whether still Resolved or already Closed.
    int ResolvedLast7Days,
    // The Open tickets, every priority from the most urgent, zeros included.
    PriorityCountResponse[] OpenByPriority);

[ApiController]
[Route("api/dashboard")]
[Authorize]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DashboardController(AppDbContext database, TimeProvider clock) : ControllerBase
{
    /// <summary>Counts the tickets the user can see. Each number has an equivalent ticket list.</summary>
    [HttpGet("summary")]
    [ProducesResponseType<DashboardSummaryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<DashboardSummaryResponse> Summary(CancellationToken cancellationToken)
    {
        var visible = database.Tickets.VisibleTo(User);
        var userId = User.GetUserId();
        var now = clock.GetUtcNow();

        // The same filters as the list, so a number and the list behind it cannot disagree.
        Task<int> CountAsync(TicketListQuery list) =>
            list.Filter(visible, userId, now).CountAsync(cancellationToken);

        var open = await visible
            .Where(t => t.Status == TicketStatus.Open)
            .GroupBy(t => t.Priority)
            .Select(group => new { Priority = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Priority, group => group.Count, cancellationToken);

        return new DashboardSummaryResponse(
            // Added up from the chart's own numbers.
            open.Values.Sum(),
            await CountAsync(new()
            {
                Status = nameof(TicketStatus.Open),
                Assignment = nameof(TicketAssignment.Unassigned),
            }),
            await CountAsync(new() { Status = nameof(TicketStatus.InProgress) }),
            await CountAsync(new() { Resolved = nameof(ResolutionWindow.Last7Days) }),
            [
                .. Enum.GetValues<TicketPriority>()
                    .OrderDescending()
                    .Select(priority => new PriorityCountResponse(priority, open.GetValueOrDefault(priority))),
            ]);
    }
}
