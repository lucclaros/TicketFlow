using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Api.Features.GitHubIssues;
using TicketFlow.Api.Features.Notifications;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The API on a test server. The AI run dispatcher and the ticket embedder are off unless
/// <paramref name="settings"/> turns them on: the test database is shared, and only the tests of each, which never
/// run alongside other tests, may take what the others queued.
/// </summary>
internal sealed class ApiFactory(
    string connectionString,
    string environment = "Testing",
    int authenticationPermitsPerMinute = 1000,
    TimeProvider? clock = null,
    CapturedLogs? logs = null,
    IReadOnlyDictionary<string, string?>? settings = null,
    HttpMessageHandler? aiService = null,
    HttpMessageHandler? gitHub = null,
    HttpMessageHandler? channel = null)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);

        if (clock is not null)
        {
            builder.ConfigureTestServices(services => services.AddSingleton(clock));
        }

        if (aiService is not null)
        {
            // In place of the network: the handler plays the AI service.
            builder.ConfigureTestServices(services => services.AddHttpClient<AiServiceClient>()
                .ConfigurePrimaryHttpMessageHandler(() => aiService));
        }

        if (gitHub is not null)
        {
            builder.ConfigureTestServices(services => services.AddHttpClient<GitHubClient>()
                .ConfigurePrimaryHttpMessageHandler(() => gitHub));
        }

        if (channel is not null)
        {
            builder.ConfigureTestServices(services => services.AddHttpClient<NotificationClient>()
                .ConfigurePrimaryHttpMessageHandler(() => channel));
        }

        if (logs is not null)
        {
            // Every level of every category, whatever the configuration says for the other providers.
            builder.ConfigureLogging(logging =>
                logging.AddProvider(logs).AddFilter<CapturedLogs>(null, LogLevel.Trace));
        }

        var configuration = new Dictionary<string, string?>
        {
            ["ConnectionStrings:TicketFlow"] = connectionString,
            ["RateLimiting:AuthenticationPermitsPerMinute"] = authenticationPermitsPerMinute.ToString(),
            ["AiRuns:DispatcherEnabled"] = "false",
            ["TicketEmbeddings:Enabled"] = "false",
            // Whatever the machine has configured, no test reaches the real one.
            ["GitHub:Mode"] = "Off",
            ["GitHub:Repository"] = null,
            ["GitHub:Token"] = null,
            ["GitHub:WebhookSecret"] = null,
            ["Notifications:Mode"] = "Off",
            ["Notifications:Channel"] = null,
            ["Notifications:WebhookUrl"] = null,
            ["Notifications:PublicUrl"] = null,
        };

        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            configuration[key] = value;
        }

        // Added last, so it wins over appsettings, user secrets and environment variables.
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration));
    }
}
