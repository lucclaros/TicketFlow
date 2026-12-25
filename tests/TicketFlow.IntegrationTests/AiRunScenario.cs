using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AiRuns;

namespace TicketFlow.IntegrationTests;

/// <summary>What the stub AI service received for one run.</summary>
internal sealed record ReceivedRun(string? Authorization, string? RunToken, string? RequestId, JsonElement Body)
{
    public Guid RunId => Body.GetProperty("runId").GetGuid();

    public Guid TicketId => Body.GetProperty("ticketId").GetGuid();
}

/// <summary>
/// Plays the AI service in place of the network: <c>GET /v1/ping</c> answers <see cref="PingStatus"/>, and
/// <c>POST /v1/runs</c> answers what <see cref="OnRun"/> returns. It counts the runs it handles at once.
/// </summary>
internal sealed class StubAiService : HttpMessageHandler
{
    private readonly ConcurrentQueue<ReceivedRun> _runs = new();
    private int _running;
    private int _maxRunning;

    public HttpStatusCode PingStatus { get; set; } = HttpStatusCode.OK;

    public Func<ReceivedRun, CancellationToken, Task<HttpResponseMessage>> OnRun { get; set; } =
        (_, _) => Task.FromResult(Answer(Succeeded()));

    public IReadOnlyCollection<ReceivedRun> Runs => _runs;

    /// <summary>What <c>POST /v1/retrieval/search</c> answers.</summary>
    public Func<HttpResponseMessage> OnSearch { get; set; } =
        () => Answer(new { model = "fake-hashing", results = Array.Empty<object>() });

    public ConcurrentQueue<(string? Authorization, JsonElement Body)> Searches { get; } = new();

    /// <summary>What <c>POST /v1/embeddings</c> answers to a text.</summary>
    public Func<string, HttpResponseMessage> OnEmbed { get; set; } = _ => new(HttpStatusCode.ServiceUnavailable);

    public ConcurrentQueue<(string? Authorization, string Text)> Embedded { get; } = new();

    public int MaxRunning => Volatile.Read(ref _maxRunning);

    public static HttpResponseMessage Answer(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    /// <summary>A successful analyze run, with one step of each kind and one model call.</summary>
    public static Dictionary<string, object?> Succeeded(string summary = "The printer jams after each page.") =>
        new()
        {
            ["status"] = "succeeded",
            ["result"] = Analysis(summary),
            ["errorCode"] = null,
            ["steps"] = new object[]
            {
                new { kind = "deterministic", name = "read_ticket", summary = "Read ticket #1.", durationMs = 1.5 },
                new { kind = "model", name = "summarize", summary = "Asked fake-chat for a summary.", durationMs = 0.25 },
            },
            ["llmCalls"] = new object[]
            {
                new
                {
                    provider = "fake",
                    model = "fake-chat",
                    purpose = "summary",
                    inputTokens = 30,
                    outputTokens = 8,
                    latencyMs = 0.5,
                    attempts = 1,
                    cost = 0.000125m,
                },
            },
        };

    /// <summary>A valid result of a triage run.</summary>
    public static Dictionary<string, object?> Triage() => new()
    {
        ["summary"] = "The printer jams. It is a device, so I propose Hardware.",
        ["stopped"] = null,
        ["readStaffDocuments"] = false,
        ["readOtherTickets"] = false,
        ["sources"] = Array.Empty<object>(),
    };

    /// <summary>A valid analysis, without sources unless documents are given: its one step cites them all.</summary>
    public static Dictionary<string, object?> Analysis(
        string summary = "The printer jams after each page.", params Guid[] documents)
    {
        var sources = documents.Select(document => new
        {
            chunkId = Guid.NewGuid(),
            documentId = document,
            title = "Printers",
            heading = "Printers > Jams",
            page = (int?)null,
            text = "Clean the rollers.",
            similarity = 0.8,
        }).ToArray();
        return new()
        {
            ["summary"] = summary,
            ["intent"] = "Have the printer working.",
            ["category"] = "Hardware",
            ["priority"] = "Medium",
            ["missingInformation"] = new[] { "The printer's model." },
            ["escalation"] = new { needed = false, reason = (string?)null },
            ["resolutionSteps"] = new[] { new { text = "Clean the rollers.", citations = sources.Select(s => s.chunkId).ToArray() } },
            ["draftReply"] = "Hello, which printer model is it?",
            ["readStaffDocuments"] = documents.Length > 0,
            ["readOtherTickets"] = false,
            ["sources"] = sources,
        };
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Get && path == "/v1/ping")
        {
            return new HttpResponseMessage(PingStatus);
        }

        if (request.Method == HttpMethod.Post && path == "/v1/retrieval/search")
        {
            Searches.Enqueue((
                request.Headers.Authorization?.ToString(),
                await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken)));
            return OnSearch();
        }

        if (request.Method == HttpMethod.Post && path == "/v1/embeddings")
        {
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var text = body.GetProperty("text").GetString()!;
            Embedded.Enqueue((request.Headers.Authorization?.ToString(), text));
            return OnEmbed(text);
        }

        if (request.Method != HttpMethod.Post || path != "/v1/runs")
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        var received = new ReceivedRun(
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues(AiServiceClient.RunTokenHeader, out var tokens) ? tokens.Single() : null,
            request.Headers.TryGetValues(AiServiceClient.RequestIdHeader, out var ids) ? ids.Single() : null,
            await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken));
        _runs.Enqueue(received);

        var running = Interlocked.Increment(ref _running);
        int seen;
        while (running > (seen = Volatile.Read(ref _maxRunning)))
        {
            Interlocked.CompareExchange(ref _maxRunning, running, seen);
        }

        try
        {
            return await OnRun(received, cancellationToken);
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }

    // The client factory disposes the handlers it rotates. This one lives as long as its test.
    protected override void Dispose(bool disposing)
    {
    }
}

/// <summary>Runs stored directly, in the states a test needs.</summary>
internal static class AiRunRows
{
    /// <summary>A finished run, which the dispatcher and the startup recovery leave alone.</summary>
    public static Task<Guid> SucceededAsync(ApiFactory factory, Guid requestedById, Guid ticketId) =>
        AddAsync(factory, requestedById, ticketId, AiRunStatus.Succeeded);

    public static async Task<Guid> AddAsync(
        ApiFactory factory, Guid requestedById, Guid ticketId, AiRunStatus status)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();

        var run = new AiRun
        {
            Id = Guid.CreateVersion7(now),
            Kind = AiRunKind.Analyze,
            Status = status,
            TicketId = ticketId,
            RequestedById = requestedById,
            CreatedAt = now,
            StartedAt = status == AiRunStatus.Queued ? null : now,
            FinishedAt = status is AiRunStatus.Succeeded or AiRunStatus.Failed ? now : null,
            Result = status == AiRunStatus.Succeeded ? """{"summary":"Stored by a test."}""" : null,
            ErrorCode = status == AiRunStatus.Failed ? AiRunErrors.Internal : null,
            Error = status == AiRunStatus.Failed ? AiRunErrors.Describe(AiRunErrors.Internal) : null,
        };

        database.AiRuns.Add(run);
        await database.SaveChangesAsync(TestContext.Current.CancellationToken);
        return run.Id;
    }
}
