using Microsoft.Extensions.Configuration;
using Npgsql;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The connection of the AI service's test role, which <c>scripts/setup-ai.sql</c> creates (AD-03). It must reach
/// the database of <see cref="TestDatabase"/>, where the migrations ran, as another user.
/// </summary>
internal static class AiTestDatabase
{
    public static string ConnectionString { get; } = Load();

    private static string Load()
    {
        var connectionString = new ConfigurationBuilder()
            .AddUserSecrets(typeof(AiTestDatabase).Assembly)
            .AddEnvironmentVariables()
            .Build()
            .GetConnectionString("TicketFlowAiTest");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Connection string 'TicketFlowAiTest' is not configured. See README.md.");
        }

        var ai = new NpgsqlConnectionStringBuilder(connectionString);
        var owner = new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString);

        if (ai.Database != owner.Database)
        {
            throw new InvalidOperationException(
                $"'TicketFlowAiTest' must use the test database, '{owner.Database}', but uses '{ai.Database}'.");
        }

        return ai.Username == owner.Username
            ? throw new InvalidOperationException(
                "'TicketFlowAiTest' must connect as the AI test role, not as the owner of the test database.")
            : connectionString;
    }
}
