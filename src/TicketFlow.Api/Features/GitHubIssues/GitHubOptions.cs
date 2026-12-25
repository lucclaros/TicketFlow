using System.Text.RegularExpressions;

namespace TicketFlow.Api.Features.GitHubIssues;

public enum GitHubMode
{
    Off,

    /// <summary>Stores the request that it would send, and sends nothing.</summary>
    Demo,

    /// <summary>Creates real issues.</summary>
    Live,
}

/// <summary>Where issues go (AD-13). Only the configuration says it: never a model, a run or a request.</summary>
public sealed partial class GitHubOptions
{
    public const string Section = "GitHub";
    public const int RepositoryMaxLength = 140;
    public const int MinWebhookSecretLength = 32;

    /// <summary>On every issue, so that people can find them.</summary>
    public const string Label = "ticketflow";

    private static readonly Uri GitHubApi = new("https://api.github.com/");

    public GitHubMode Mode { get; set; }

    /// <summary>As <c>owner/name</c>.</summary>
    public string? Repository { get; set; }

    /// <summary>
    /// A fine-grained token for that repository only, with write access to its issues. From an environment variable or
    /// the user secrets, never from a file of the repository.
    /// </summary>
    public string? Token { get; set; }

    /// <summary>What GitHub signs its deliveries with. Without it there is no webhook.</summary>
    public string? WebhookSecret { get; set; }

    /// <summary>GitHub's own API, or a fake one on this machine: the token goes nowhere else.</summary>
    public Uri ApiUrl { get; set; } = GitHubApi;

    /// <summary>How often it looks for issues to try again.</summary>
    public int PollSeconds { get; set; } = 10;

    public bool AcceptsWebhooks => Mode == GitHubMode.Live && !string.IsNullOrEmpty(WebhookSecret);

    public bool IsRepository(string? name) => string.Equals(name, Repository, StringComparison.OrdinalIgnoreCase);

    internal static bool IsRepositoryName(string? name) =>
        name is { Length: <= RepositoryMaxLength } && RepositoryName().IsMatch(name)
        && name.Split('/')[1] is not ("." or "..");

    internal static bool IsAllowedApi(Uri? url) =>
        url is { IsAbsoluteUri: true, UserInfo: "", Query: "", Fragment: "" }
        && (url == GitHubApi || (url.IsLoopback && url.Scheme is "http" or "https"));

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9._-]{1,100}\z")]
    private static partial Regex RepositoryName();
}
