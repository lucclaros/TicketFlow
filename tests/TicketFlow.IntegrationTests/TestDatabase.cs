using Microsoft.Extensions.Configuration;
using Npgsql;

namespace TicketFlow.IntegrationTests;

internal static class TestDatabase
{
    public static string ConnectionString { get; } = Load();

    private static string Load()
    {
        var connectionString = new ConfigurationBuilder()
            .AddUserSecrets(typeof(TestDatabase).Assembly)
            .AddEnvironmentVariables()
            .Build()
            .GetConnectionString("TicketFlowTest");

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("Connection string 'TicketFlowTest' is not configured. See README.md.");
        }

        // Guard against pointing the tests at a development or production database.
        var database = new NpgsqlConnectionStringBuilder(connectionString).Database;

        return database?.EndsWith("_test", StringComparison.Ordinal) == true
            ? connectionString
            : throw new InvalidOperationException($"Test database name must end with '_test', but was '{database}'.");
    }
}
