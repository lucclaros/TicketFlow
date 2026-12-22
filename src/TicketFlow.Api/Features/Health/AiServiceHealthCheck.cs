using Microsoft.Extensions.Diagnostics.HealthChecks;
using TicketFlow.Api.Features.AiRuns;

namespace TicketFlow.Api.Features.Health;

/// <summary>
/// Asks the AI service whether it answers to the API's key. A service that is down or refuses the key
/// degrades the API's health, as ticketing keeps working without it. A service left unconfigured does
/// not: AI is then off by choice.
/// </summary>
public sealed class AiServiceHealthCheck(AiServiceClient client) : IHealthCheck
{
    public const string StateKey = "state";

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var state = await client.PingAsync(cancellationToken);
        var data = new Dictionary<string, object> { [StateKey] = state };

        return state is AiServiceState.Available or AiServiceState.NotConfigured
            ? HealthCheckResult.Healthy(data: data)
            : new HealthCheckResult(context.Registration.FailureStatus, data: data);
    }
}
