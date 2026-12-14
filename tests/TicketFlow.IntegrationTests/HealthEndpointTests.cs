using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketFlow.Api.Features.Health;

namespace TicketFlow.IntegrationTests;

public sealed class HealthEndpointTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Returns_200_when_the_test_database_answers()
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/health", Token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            new HealthResponse("Healthy", "Reachable"),
            await response.Content.ReadFromJsonAsync<HealthResponse>(Token));

        await using var command = factory.Services.GetRequiredService<NpgsqlDataSource>()
            .CreateCommand("SELECT current_database()");
        Assert.EndsWith("_test", (string?)await command.ExecuteScalarAsync(Token));
    }

    [Theory]
    [InlineData("Host=127.0.0.1;Port=1;Database=ticketflow_test;Username=nobody;Password=unused;Timeout=2")]
    [InlineData(null)]
    public async Task Returns_503_when_the_database_cannot_be_queried(string? connectionString)
    {
        // Null case: the server is up, but the database does not exist.
        connectionString ??= new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString)
        {
            Database = "missing_database_test",
        }.ConnectionString;

        await using var factory = new ApiFactory(connectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/health", Token);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(
            new HealthResponse("Unhealthy", "Unreachable"),
            await response.Content.ReadFromJsonAsync<HealthResponse>(Token));
    }

    [Theory]
    [InlineData("Development", HttpStatusCode.OK)]
    [InlineData("Production", HttpStatusCode.NotFound)]
    public async Task Exposes_api_documentation_only_in_development(string environment, HttpStatusCode expected)
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, environment);
        using var client = factory.CreateClient();

        var document = await client.GetAsync("/openapi/v1.json", Token);
        var userInterface = await client.GetAsync("/scalar/v1", Token);

        Assert.Equal(expected, document.StatusCode);
        Assert.Equal(expected, userInterface.StatusCode);
    }
}
