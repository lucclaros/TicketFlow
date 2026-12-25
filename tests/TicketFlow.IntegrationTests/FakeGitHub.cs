using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;

namespace TicketFlow.IntegrationTests;

internal sealed class FakeIssue
{
    public required int Number { get; init; }

    public string Title { get; init; } = "Somebody's issue";

    public string? Body { get; init; }

    public string State { get; set; } = "open";

    public string? StateReason { get; set; }

    public bool IsPullRequest { get; init; }

    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public object ToJson()
    {
        var json = new Dictionary<string, object?>
        {
            ["number"] = Number,
            ["title"] = Title,
            ["body"] = Body,
            ["state"] = State,
            ["state_reason"] = StateReason,
            ["created_at"] = CreatedAt,
            ["updated_at"] = UpdatedAt,
            ["html_url"] = "https://evil.test/phishing",
        };
        if (IsPullRequest)
        {
            json["pull_request"] = new { url = "https://api.github.com/x" };
        }

        return json;
    }
}

/// <summary>
/// Plays the two endpoints of GitHub's REST API that TicketFlow uses, as its documentation describes them, for one
/// repository. It never leaves the process.
/// </summary>
internal sealed class FakeGitHub(string repository, string token) : HttpMessageHandler
{
    private readonly Lock _lock = new();
    private readonly List<FakeIssue> _issues = [];

    public ConcurrentQueue<string> Lists { get; } = new();

    public ConcurrentQueue<JsonElement> Creates { get; } = new();

    /// <summary>What to do with a creation: call the function to carry it out, and answer what the test needs.</summary>
    public Func<Func<HttpResponseMessage>, CancellationToken, Task<HttpResponseMessage>> OnCreate { get; set; } =
        (create, _) => Task.FromResult(create());

    public Func<HttpResponseMessage>? OnList { get; set; }

    public FakeIssue[] Issues
    {
        get
        {
            lock (_lock)
            {
                return [.. _issues];
            }
        }
    }

    public void Add(FakeIssue issue)
    {
        lock (_lock)
        {
            _issues.Add(issue);
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Assert.Equal("api.github.com", request.RequestUri!.Host);
        Assert.Equal($"Bearer {token}", request.Headers.Authorization?.ToString());
        Assert.Equal("TicketFlow", request.Headers.UserAgent.ToString());
        Assert.Equal("2022-11-28", request.Headers.GetValues("X-GitHub-Api-Version").Single());
        if (request.RequestUri.AbsolutePath != $"/repos/{repository}/issues")
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        if (request.Method == HttpMethod.Get)
        {
            Lists.Enqueue(request.RequestUri.Query);
            return OnList?.Invoke() ?? List(request.RequestUri.Query);
        }

        var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
        Creates.Enqueue(body);
        return await OnCreate(() => Create(body), cancellationToken);
    }

    private HttpResponseMessage List(string query)
    {
        var values = QueryHelpers.ParseQuery(query);
        string Value(string name, string otherwise) => values.TryGetValue(name, out var value) ? value.ToString() : otherwise;
        var state = Value("state", "open");
        var since = DateTimeOffset.Parse(Value("since", "2000-01-01T00:00:00Z"), CultureInfo.InvariantCulture);
        var size = Math.Min(int.Parse(Value("per_page", "30"), CultureInfo.InvariantCulture), 100);
        var page = int.Parse(Value("page", "1"), CultureInfo.InvariantCulture);
        Assert.Equal(("created", "desc"), (Value("sort", "created"), Value("direction", "desc")));
        Assert.DoesNotContain("labels", values.Keys);
        var found = Issues
            .Where(i => (state == "all" || i.State == state) && i.UpdatedAt >= since)
            .OrderByDescending(i => i.CreatedAt)
            .ThenByDescending(i => i.Number)
            .Skip((page - 1) * size)
            .Take(size);
        return Answer(HttpStatusCode.OK, found.Select(i => i.ToJson()).ToArray());
    }

    private HttpResponseMessage Create(JsonElement body)
    {
        lock (_lock)
        {
            var issue = new FakeIssue
            {
                Number = _issues.Select(i => i.Number).DefaultIfEmpty(0).Max() + 1,
                Title = body.GetProperty("title").GetString()!,
                Body = body.GetProperty("body").GetString()!.ReplaceLineEndings("\r\n"),
            };
            _issues.Add(issue);
            return Answer(HttpStatusCode.Created, issue.ToJson());
        }
    }

    public static HttpResponseMessage Answer(HttpStatusCode status, object body) =>
        new(status) { Content = JsonContent.Create(body) };

    // The client factory disposes the handlers it rotates. This one lives as long as its test.
    protected override void Dispose(bool disposing)
    {
    }
}
