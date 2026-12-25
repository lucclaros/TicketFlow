namespace TicketFlow.Api.Features.GitHubIssues;

/// <summary>Why an issue is not on GitHub. What GitHub answered is never stored or shown.</summary>
public static class GitHubErrors
{
    public const string Unavailable = "github_unavailable";
    public const string RateLimited = "github_rate_limited";
    public const string Refused = "github_refused";
    public const string NotFound = "github_repository_not_found";
    public const string Moved = "github_repository_moved";
    public const string Invalid = "github_invalid_issue";
    public const string TooManyIssues = "github_too_many_issues";
    public const string ConfigurationChanged = "github_configuration_changed";

    public static string Describe(string code) => code switch
    {
        Unavailable => "GitHub did not answer, or answered with an error.",
        RateLimited => "GitHub asked to wait before the next request.",
        Refused => "GitHub refused the token, or it may not create issues in the repository.",
        NotFound => "GitHub has no such repository for this token, or its issues are off.",
        Moved => "The repository has another name or address now. The configuration must say the new one.",
        Invalid => "GitHub did not accept the issue.",
        TooManyIssues => "The repository has too many recent issues to be sure that this one is not there already.",
        ConfigurationChanged => "The repository in the configuration changed after the approval.",
        _ => "The issue could not be created.",
    };
}

/// <summary>A request to GitHub that did not work.</summary>
public sealed class GitHubException(string code, bool canRetry, string detail, DateTimeOffset? retryAt = null)
    : Exception(detail)
{
    /// <summary>One of <see cref="GitHubErrors"/>.</summary>
    public string Code { get; } = code;

    public bool CanRetry { get; } = canRetry;

    /// <summary>Whether GitHub may have done what was asked: it did not refuse it.</summary>
    public bool MayHaveWorked => Code == GitHubErrors.Unavailable;

    /// <summary>Not before this, when GitHub said so.</summary>
    public DateTimeOffset? RetryAt { get; } = retryAt;
}
