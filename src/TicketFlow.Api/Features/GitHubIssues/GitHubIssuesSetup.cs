using Microsoft.Extensions.Options;

namespace TicketFlow.Api.Features.GitHubIssues;

public static class GitHubIssuesSetup
{
    public static IServiceCollection AddGitHubIssues(this IServiceCollection services)
    {
        // No message repeats a value: one of them could be the token.
        services.AddOptions<GitHubOptions>()
            .BindConfiguration(GitHubOptions.Section)
            .Validate(o => Enum.IsDefined(o.Mode), "GitHub:Mode must be Off, Demo or Live.")
            .Validate(
                o => o.Mode == GitHubMode.Off || GitHubOptions.IsRepositoryName(o.Repository),
                "GitHub:Repository must be owner/name. See README.md.")
            .Validate(
                o => o.Mode != GitHubMode.Live || (o.Token is { Length: > 0 } token && token.All(c => c is > ' ' and <= '~')),
                "GitHub:Mode Live needs GitHub:Token. See README.md.")
            .Validate(
                o => string.IsNullOrEmpty(o.WebhookSecret)
                    || o.WebhookSecret.Length >= GitHubOptions.MinWebhookSecretLength,
                $"GitHub:WebhookSecret must have at least {GitHubOptions.MinWebhookSecretLength} characters.")
            .Validate(
                o => GitHubOptions.IsAllowedApi(o.ApiUrl),
                "GitHub:ApiUrl must be https://api.github.com or an address of this machine.")
            .Validate(o => o.PollSeconds is >= 1 and <= 300, "GitHub:PollSeconds must be between 1 and 300.")
            .ValidateOnStart();

        services.AddSingleton<GitHubIssueQueue>();
        services.AddHostedService<GitHubIssueSender>();
        services.AddHttpClient<GitHubClient>((provider, http) =>
            {
                var url = provider.GetRequiredService<IOptions<GitHubOptions>>().Value.ApiUrl.AbsoluteUri;
                http.BaseAddress = new Uri(url.EndsWith('/') ? url : url + "/");
                http.Timeout = TimeSpan.FromSeconds(20);
                http.MaxResponseContentBufferSize = GitHubClient.MaxAnswerBytes;
            })
            // A redirect would carry the token, and the issue, somewhere that nobody approved.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
            })
            .RedactLoggedHeaders(_ => true);

        return services;
    }
}
