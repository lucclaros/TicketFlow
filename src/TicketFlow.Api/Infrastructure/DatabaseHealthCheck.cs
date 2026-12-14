using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace TicketFlow.Api.Infrastructure;

/// <summary>Runs a query against PostgreSQL to prove that the database answers.</summary>
public sealed class DatabaseHealthCheck(NpgsqlDataSource dataSource) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand("SELECT 1");
        await command.ExecuteScalarAsync(cancellationToken);

        // Exceptions are logged and reported as unhealthy by the health check service.
        return HealthCheckResult.Healthy();
    }
}
