using Microsoft.Extensions.Options;

namespace TicketFlow.Api.Features.AiRuns;

public static class AiRunsSetup
{
    /// <summary>The runs' options, the AI service's client and the dispatcher.</summary>
    public static IServiceCollection AddAiRuns(this IServiceCollection services)
    {
        services.AddOptions<AiServiceOptions>()
            .BindConfiguration(AiServiceOptions.Section)
            .Validate(
                options => (options.BaseUrl is null) == string.IsNullOrEmpty(options.ServiceKey),
                "Set both AiService:BaseUrl and AiService:ServiceKey, or neither. See README.md.")
            .Validate(
                options => options.BaseUrl is null
                    || (options.BaseUrl.IsAbsoluteUri && options.BaseUrl.Scheme is "http" or "https"),
                "AiService:BaseUrl must be an absolute http or https URL.")
            .Validate(
                options => options.ServiceKey is null || options.ServiceKey.Length >= AiServiceOptions.MinServiceKeyLength,
                $"AiService:ServiceKey must have at least {AiServiceOptions.MinServiceKeyLength} characters.")
            .ValidateOnStart();

        services.AddOptions<AiRunOptions>()
            .BindConfiguration(AiRunOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<AiRunQueue>();
        services.AddHostedService<AiRunDispatcher>();

        services.AddHttpClient<AiServiceClient>((provider, http) =>
            {
                if (provider.GetRequiredService<IOptions<AiServiceOptions>>().Value.BaseUrl is { } baseUrl)
                {
                    // Relative paths resolve under the base URL's own path only when it ends with a slash.
                    http.BaseAddress = baseUrl.AbsoluteUri.EndsWith('/') ? baseUrl : new Uri(baseUrl.AbsoluteUri + "/");
                }

                // The dispatcher's run timeout and the health check's own timeout apply instead.
                http.Timeout = Timeout.InfiniteTimeSpan;
                http.MaxResponseContentBufferSize = AiServiceClient.MaxAnswerBytes;
            })
            // A redirect or a proxy would carry the run's token somewhere else.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseProxy = false,
                UseCookies = false,
            })
            .RedactLoggedHeaders(_ => true);

        return services;
    }
}
