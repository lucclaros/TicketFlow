using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using TicketFlow.Api.Features.AiRuns;

namespace TicketFlow.Api.Features.Health;

public static class HealthCheckNames
{
    public const string Database = "database";
    public const string Ai = "ai";
}

[ApiController]
[Route("api/health")]
public sealed class HealthController(HealthCheckService healthChecks) : ControllerBase
{
    /// <summary>
    /// Reports whether the API can query its database, and whether the AI service answers. Without the
    /// database the API is unhealthy (503); without the AI service it is degraded (200), as ticketing keeps
    /// working.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HealthResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<HealthResponse>> Get(CancellationToken cancellationToken)
    {
        var report = await healthChecks.CheckHealthAsync(cancellationToken);

        // A check that timed out or threw has no data: the AI service did not answer in time.
        var ai = report.Entries.TryGetValue(HealthCheckNames.Ai, out var aiEntry)
            && aiEntry.Data.TryGetValue(AiServiceHealthCheck.StateKey, out var state)
            && state is AiServiceState known
                ? known
                : AiServiceState.Unavailable;

        if (!report.Entries.TryGetValue(HealthCheckNames.Database, out var database)
            || database.Status != HealthStatus.Healthy)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable, new HealthResponse("Unhealthy", "Unreachable", ai.ToString()));
        }

        var status = ai is AiServiceState.Available or AiServiceState.NotConfigured ? "Healthy" : "Degraded";
        return Ok(new HealthResponse(status, "Reachable", ai.ToString()));
    }
}

/// <summary>
/// <c>Status</c> is Healthy, Degraded or Unhealthy; <c>Database</c> is Reachable or Unreachable; <c>Ai</c> is
/// Available, NotConfigured, Rejected (the service refuses the API's key) or Unavailable.
/// </summary>
public sealed record HealthResponse(string Status, string Database, string Ai);
