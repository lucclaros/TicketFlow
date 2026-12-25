using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace TicketFlow.Api.Features.GitHubIssues;

/// <summary>An issue as GitHub describes it, with only the fields that are used. Its text is data.</summary>
public sealed record GitHubIssueState(
    [property: JsonPropertyName("number")] int Number,
    [property: JsonPropertyName("state")] string? State,
    [property: JsonPropertyName("state_reason")] string? StateReason,
    [property: JsonPropertyName("updated_at")] DateTimeOffset? UpdatedAt,
    [property: JsonPropertyName("created_at")] DateTimeOffset? CreatedAt,
    [property: JsonPropertyName("body")] string? Body,
    [property: JsonPropertyName("pull_request")] JsonElement? PullRequest)
{
    public bool IsClosed => State == "closed";
}

/// <summary>The two requests to GitHub's REST API. It never logs or repeats what GitHub answered.</summary>
public sealed class GitHubClient(HttpClient http, IOptions<GitHubOptions> options, TimeProvider clock)
{
    public const string ApiVersion = "2022-11-28";
    public const int MaxAnswerBytes = 16 * 1024 * 1024;
    public const int PageSize = 50;
    public const int MaxPages = 10;

    /// <summary>
    /// The oldest issue with this line that was created since then, open or closed. It reads the list and not the
    /// search, which lags behind (R-002-2), and it does not filter by label: GitHub silently leaves the label out when
    /// the token may not set it, and the issue would be missed.
    /// </summary>
    public async Task<GitHubIssueState?> FindAsync(
        string repository, string marker, DateTimeOffset since, CancellationToken cancellationToken)
    {
        GitHubIssueState? found = null;
        var from = since.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        for (var page = 1; page <= MaxPages; page++)
        {
            using var request = Request(
                HttpMethod.Get,
                $"repos/{repository}/issues?state=all&sort=created&direction=desc&since={Uri.EscapeDataString(from)}"
                + $"&per_page={PageSize}&page={page}");
            var issues = await SendAsync<GitHubIssueState?[]>(request, HttpStatusCode.OK, cancellationToken);

            // The newest are first, so the last one found is the oldest.
            found = issues.LastOrDefault(i => i is { Number: > 0, PullRequest: null }
                && HasLine(i.Body, marker)) ?? found;
            if (issues.Length < PageSize || issues[^1]?.CreatedAt < since)
            {
                return found;
            }
        }

        return found ?? throw new GitHubException(
            GitHubErrors.TooManyIssues, canRetry: false, $"More than {MaxPages * PageSize} issues to look through.");
    }

    public async Task<GitHubIssueState> CreateAsync(
        string repository, string title, string body, CancellationToken cancellationToken)
    {
        using var request = Request(HttpMethod.Post, $"repos/{repository}/issues");
        request.Content = JsonContent.Create(new { title, body, labels = new[] { GitHubOptions.Label } });
        var issue = await SendAsync<GitHubIssueState>(request, HttpStatusCode.Created, cancellationToken);
        // It may have been created: the next attempt looks for it.
        return issue.Number > 0 ? issue : throw Unreadable();
    }

    private static bool HasLine(string? body, string line) =>
        body?.Split('\n').Any(l => l.Trim() == line) == true;

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.Token);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd("TicketFlow");
        request.Headers.Add("X-GitHub-Api-Version", ApiVersion);
        return request;
    }

    private async Task<T> SendAsync<T>(
        HttpRequestMessage request, HttpStatusCode expected, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if (response.StatusCode != expected)
            {
                throw await FailureAsync(response, cancellationToken);
            }

            return await response.Content.ReadFromJsonAsync<T>(cancellationToken) ?? throw Unreadable();
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The client's own time limit. GitHub may still carry the request out.
            throw new GitHubException(GitHubErrors.Unavailable, canRetry: true, "It took too long.");
        }
        catch (HttpRequestException error)
        {
            throw new GitHubException(GitHubErrors.Unavailable, canRetry: true, $"No answer: {error.HttpRequestError}.");
        }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw Unreadable();
        }
    }

    private async Task<GitHubException> FailureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var status = (int)response.StatusCode;
        var detail = $"HTTP {status}.";
        if (status == 429 || (status == 403 && await IsRateLimitAsync(response, cancellationToken)))
        {
            return new(GitHubErrors.RateLimited, canRetry: true, detail, RetryAt(response));
        }

        return status switch
        {
            408 or >= 500 => new(GitHubErrors.Unavailable, canRetry: true, detail, RetryAt(response)),
            >= 300 and < 400 => new(GitHubErrors.Moved, canRetry: false, detail),
            401 or 403 => new(GitHubErrors.Refused, canRetry: false, detail),
            404 or 410 => new(GitHubErrors.NotFound, canRetry: false, detail),
            400 or 422 => new(GitHubErrors.Invalid, canRetry: false, detail),
            // Another success is an answer that we do not know, and the issue may exist.
            >= 200 and < 300 => Unreadable(),
            _ => new(GitHubErrors.Refused, canRetry: false, detail),
        };
    }

    /// <summary>A 403 is a refusal, unless a header or, for a secondary limit, only the message says otherwise.</summary>
    private static async Task<bool> IsRateLimitAsync(HttpResponseMessage response, CancellationToken cancellationToken) =>
        response.Headers.RetryAfter is not null
        || Header(response, "X-RateLimit-Remaining") == "0"
        || (await response.Content.ReadAsStringAsync(cancellationToken))
            .Contains("rate limit", StringComparison.OrdinalIgnoreCase);

    private DateTimeOffset? RetryAt(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter is { } wait)
        {
            return wait.Date ?? clock.GetUtcNow() + wait.Delta;
        }

        return Header(response, "X-RateLimit-Remaining") == "0"
            && long.TryParse(Header(response, "X-RateLimit-Reset"), NumberStyles.None, CultureInfo.InvariantCulture, out var reset)
            && reset <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
                ? DateTimeOffset.FromUnixTimeSeconds(reset)
                : null;
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private static GitHubException Unreadable() =>
        new(GitHubErrors.Unavailable, canRetry: true, "The answer could not be read.");
}
