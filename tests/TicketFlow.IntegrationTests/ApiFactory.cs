using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace TicketFlow.IntegrationTests;

internal sealed class ApiFactory(
    string connectionString,
    string environment = "Testing",
    int authenticationPermitsPerMinute = 1000,
    TimeProvider? clock = null,
    CapturedLogs? logs = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);

        if (clock is not null)
        {
            builder.ConfigureTestServices(services => services.AddSingleton(clock));
        }

        if (logs is not null)
        {
            // Every level of every category, whatever the configuration says for the other providers.
            builder.ConfigureLogging(logging =>
                logging.AddProvider(logs).AddFilter<CapturedLogs>(null, LogLevel.Trace));
        }

        // Added last, so it wins over appsettings, user secrets and environment variables.
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TicketFlow"] = connectionString,
                ["RateLimiting:AuthenticationPermitsPerMinute"] = authenticationPermitsPerMinute.ToString(),
            }));
    }
}
