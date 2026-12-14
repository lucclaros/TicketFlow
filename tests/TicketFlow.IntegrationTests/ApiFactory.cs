using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace TicketFlow.IntegrationTests;

internal sealed class ApiFactory(
    string connectionString,
    string environment = "Testing",
    int authenticationPermitsPerMinute = 1000)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);

        // Added last, so it wins over appsettings, user secrets and environment variables.
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:TicketFlow"] = connectionString,
                ["RateLimiting:AuthenticationPermitsPerMinute"] = authenticationPermitsPerMinute.ToString(),
            }));
    }
}
