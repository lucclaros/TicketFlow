using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

// The dispatcher takes any queued run in the shared database and fails the ones left running at startup,
// so these tests never run alongside the others, and each one starts from an empty queue (StartAsync).
[CollectionDefinition(nameof(AiRunTests), DisableParallelization = true)]
public sealed class AiRunTestsCollection;

/// <summary>AI runs (P1.4): the endpoints, the dispatcher and its token, against a stub AI service.</summary>
[Collection(nameof(AiRunTests))]
public sealed class AiRunTests : IAsyncDisposable
{
    private const string ServiceKey = "ai-run-test-service-key-0123456789-abcdefgh";
    private const int TimeoutSeconds = 30;
    private const int TokenMarginSeconds = 20;

    private readonly List<ApiFactory> _factories = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (var factory in _factories)
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_run_reads_the_ticket_as_its_starter_and_stores_its_outcome()
    {
        var stub = new StubAiService();
        var (factory, agent, ticket) = await StartAsync(stub);
        var api = factory.CreateClient();
        HttpStatusCode? readDuringTheRun = null;
        stub.OnRun = async (run, cancellationToken) =>
        {
            // The AI service reads the ticket with the run's token, as the agent who started the run.
            readDuringTheRun = (await GetWithTokenAsync(api, $"/api/tickets/{run.TicketId}", run.RunToken!)).StatusCode;
            return StubAiService.Answer(StubAiService.Succeeded());
        };

        var started = await agent.SendAsync(HttpMethod.Post, $"/api/tickets/{ticket}/ai/runs", new { kind = "Analyze" });

        var body = await Expect.StatusAsync(HttpStatusCode.Accepted, started);
        var id = body.GetProperty("id").GetGuid();
        Assert.Equal("Queued", body.GetProperty("status").GetString());
        Assert.Equal($"/api/ai/runs/{id}", started.Headers.Location?.AbsolutePath);

        var run = await FinishedAsync(agent, id);
        Assert.Equal("Succeeded", run.GetProperty("status").GetString());
        Assert.Equal("Analyze", run.GetProperty("kind").GetString());
        Assert.Equal(ticket, run.GetProperty("ticketId").GetGuid());
        Assert.Equal("Alex", run.GetProperty("requestedByName").GetString());
        Assert.Equal("The printer jams after each page.", run.GetProperty("result").GetProperty("summary").GetString());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("errorCode").ValueKind);
        Assert.True(run.GetProperty("finishedAt").GetDateTimeOffset() >= run.GetProperty("startedAt").GetDateTimeOffset());
        (string?, string?, string?)[] steps =
        [
            ("Deterministic", "read_ticket", "Read ticket #1."),
            ("Model", "summarize", "Asked fake-chat for a summary."),
        ];
        Assert.Equal(
            steps,
            run.GetProperty("steps").EnumerateArray().Select(step => (
                step.GetProperty("kind").GetString(),
                step.GetProperty("name").GetString(),
                step.GetProperty("summary").GetString())));
        var call = Assert.Single(run.GetProperty("llmCalls").EnumerateArray());
        Assert.Equal("fake-chat", call.GetProperty("model").GetString());
        Assert.Equal(0.000125m, call.GetProperty("cost").GetDecimal());
        var usage = run.GetProperty("usage");
        Assert.Equal((1, 30, 8, 0.000125m), (
            usage.GetProperty("calls").GetInt32(),
            usage.GetProperty("inputTokens").GetInt32(),
            usage.GetProperty("outputTokens").GetInt32(),
            usage.GetProperty("cost").GetDecimal()));

        // What the AI service received: the key in one header, the run's token in another, the run's ID.
        var received = Assert.Single(stub.Runs);
        Assert.Equal($"Bearer {ServiceKey}", received.Authorization);
        Assert.StartsWith("tfd_", received.RunToken);
        Assert.Equal(id.ToString(), received.RequestId);
        Assert.Equal(
            ["runId", "kind", "ticketId", "audiences", "categories", "timeLimitSeconds"],
            received.Body.EnumerateObject().Select(property => property.Name));
        Assert.Equal((id, "analyze", ticket), (received.RunId, received.Body.GetProperty("kind").GetString(), received.TicketId));
        Assert.Equal(
            ["Staff", "Everyone"], received.Body.GetProperty("audiences").EnumerateArray().Select(a => a.GetString()));
        Assert.Contains("Hardware", received.Body.GetProperty("categories").EnumerateArray().Select(c => c.GetString()));
        // Less than the run's limit, so that the trace of a run it stops still arrives.
        Assert.Equal(TimeoutSeconds - 5, received.Body.GetProperty("timeLimitSeconds").GetDouble());
        Assert.Equal(HttpStatusCode.OK, readDuringTheRun);

        // The token lived for the run's time limit plus the margin, and was revoked when the run ended.
        var token = await StoredTokenAsync(factory, id);
        Assert.Equal(TimeSpan.FromSeconds(TimeoutSeconds + TokenMarginSeconds), token.ExpiresAt - token.CreatedAt);
        Assert.NotNull(token.RevokedAt);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await GetWithTokenAsync(api, $"/api/tickets/{ticket}", received.RunToken!)).StatusCode);

        // The ticket's history of runs, newest first.
        var second = await StartedAsync(agent, ticket);
        await FinishedAsync(agent, second);
        var history = await Expect.StatusAsync(
            HttpStatusCode.OK, await agent.Client.GetAsync($"/api/tickets/{ticket}/ai/runs", Token));
        Assert.Equal([second, id], history.EnumerateArray().Select(entry => entry.GetProperty("id").GetGuid()));
        Assert.All(history.EnumerateArray(), entry => Assert.Equal("Succeeded", entry.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task Only_staff_can_start_and_read_runs()
    {
        var (factory, agent, ticket) = await StartAsync(new StubAiService(), dispatcher: false);
        var requester = await Person.SignInAsync(factory, Roles.Requester, "Rita");
        var admin = await Person.SignInAsync(factory, Roles.Administrator, "Ada");
        var own = await requester.OpenTicketAsync();
        var run = await StartedAsync(agent, ticket);

        await Expect.StatusAsync(
            HttpStatusCode.Forbidden,
            await requester.SendAsync(HttpMethod.Post, $"/api/tickets/{own}/ai/runs", new { kind = "Analyze" }));
        await Expect.StatusAsync(HttpStatusCode.Forbidden, await requester.Client.GetAsync($"/api/ai/runs/{run}", Token));
        await Expect.StatusAsync(
            HttpStatusCode.Forbidden, await requester.Client.GetAsync($"/api/tickets/{own}/ai/runs", Token));

        var anonymous = factory.CreateClient();
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync($"/api/tickets/{ticket}/ai/runs", new { kind = "Analyze" }, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/ai/runs/{run}", Token)).StatusCode);

        // Another staff member reads it too.
        await Expect.StatusAsync(HttpStatusCode.OK, await admin.Client.GetAsync($"/api/ai/runs/{run}", Token));

        // A token reads tickets only: it can neither start runs nor read them.
        await using var scope = factory.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<AccessTokenService>().CreateDelegatedAsync(
            agent.Id, await AiRunRows.SucceededAsync(factory, agent.Id, ticket), [.. AccessTokenScopes.All],
            TimeSpan.FromMinutes(5), Token);
        var withToken = factory.CreateClient();
        withToken.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden,
            "access_token_not_accepted",
            await withToken.PostAsJsonAsync($"/api/tickets/{ticket}/ai/runs", new { kind = "Analyze" }, Token));
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "access_token_not_accepted", await withToken.GetAsync($"/api/ai/runs/{run}", Token));
    }

    [Fact]
    public async Task A_run_needs_a_known_kind_and_a_ticket_that_exists()
    {
        var (_, agent, ticket) = await StartAsync(new StubAiService(), dispatcher: false);

        foreach (var body in new object[] { new { }, new { kind = "Summarize" }, new { kind = 1 }, new { kind = (string?)null } })
        {
            await Expect.StatusAsync(
                HttpStatusCode.BadRequest, await agent.SendAsync(HttpMethod.Post, $"/api/tickets/{ticket}/ai/runs", body));
        }

        await Expect.ProblemAsync(
            HttpStatusCode.NotFound,
            "ticket_not_found",
            await agent.SendAsync(HttpMethod.Post, $"/api/tickets/{Guid.NewGuid()}/ai/runs", new { kind = "Analyze" }));
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ticket_not_found", await agent.Client.GetAsync($"/api/tickets/{Guid.NewGuid()}/ai/runs", Token));
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ai_run_not_found", await agent.Client.GetAsync($"/api/ai/runs/{Guid.NewGuid()}", Token));
    }

    [Fact]
    public async Task Without_the_ai_service_configured_runs_are_refused()
    {
        var factory = Track(new ApiFactory(TestDatabase.ConnectionString));
        var agent = await Person.SignInAsync(factory, Roles.SupportAgent, "Alex");
        var ticket = await (await Person.SignInAsync(factory, Roles.Requester, "Rita")).OpenTicketAsync();

        await Expect.ProblemAsync(
            HttpStatusCode.ServiceUnavailable,
            AiRunErrors.NotConfigured,
            await agent.SendAsync(HttpMethod.Post, $"/api/tickets/{ticket}/ai/runs", new { kind = "Analyze" }));

        await using var scope = factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().AiRuns.AnyAsync(r => r.TicketId == ticket, Token));
    }

    [Fact]
    public async Task When_the_ai_service_is_down_the_run_fails_and_ticketing_still_works()
    {
        // Nothing listens on port 1, and no stub replaces the network.
        var (factory, agent, ticket) = await StartAsync(stub: null, baseUrl: "http://127.0.0.1:1");

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal("Failed", run.GetProperty("status").GetString());
        Assert.Equal(AiRunErrors.Unavailable, run.GetProperty("errorCode").GetString());
        Assert.Equal("The AI service could not be reached.", run.GetProperty("error").GetString());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("result").ValueKind);
        Assert.Empty(run.GetProperty("steps").EnumerateArray());
        Assert.NotNull((await StoredTokenAsync(factory, run.GetProperty("id").GetGuid())).RevokedAt);

        var health = await Expect.StatusAsync(HttpStatusCode.OK, await agent.Client.GetAsync("/api/health", Token));
        Assert.Equal(("Degraded", "Unavailable"), (health.GetProperty("status").GetString(), health.GetProperty("ai").GetString()));
        await Expect.StatusAsync(HttpStatusCode.OK, await agent.Client.GetAsync($"/api/tickets/{ticket}", Token));
        await Expect.StatusAsync(HttpStatusCode.OK, await agent.AssignAsync(ticket, agent.Id));
        await Expect.StatusAsync(HttpStatusCode.Created, await agent.CommentAsync(ticket, "Looking into it without AI."));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, AiRunErrors.Rejected)]
    [InlineData(HttpStatusCode.Forbidden, AiRunErrors.Rejected)]
    [InlineData(HttpStatusCode.ServiceUnavailable, AiRunErrors.Unavailable)]
    [InlineData(HttpStatusCode.InternalServerError, AiRunErrors.InvalidAnswer)]
    [InlineData(HttpStatusCode.UnprocessableEntity, AiRunErrors.InvalidAnswer)]
    public async Task An_error_answer_of_the_ai_service_fails_the_run(HttpStatusCode status, string code)
    {
        var stub = new StubAiService
        {
            OnRun = (_, _) => Task.FromResult(StubAiService.Answer(new { code = "refused" }, status)),
        };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal(("Failed", code), (run.GetProperty("status").GetString(), run.GetProperty("errorCode").GetString()));
        Assert.Equal(AiRunErrors.Describe(code), run.GetProperty("error").GetString());
    }

    public static TheoryData<string, string> UnusableAnswers() => new()
    {
        { "not JSON", "The printer jams." },
        { "null", "null" },
        { "no steps", """{"status":"succeeded","result":{"summary":"S"},"errorCode":null,"llmCalls":[]}""" },
        { "unknown status", """{"status":"done","result":{"summary":"S"},"errorCode":null,"steps":[],"llmCalls":[]}""" },
        { "success with an error", """{"status":"succeeded","result":{"summary":"S"},"errorCode":"model_timeout","steps":[],"llmCalls":[]}""" },
        { "success without a result", """{"status":"succeeded","result":null,"errorCode":null,"steps":[],"llmCalls":[]}""" },
        { "a result without a summary", """{"status":"succeeded","result":{"answer":"S"},"errorCode":null,"steps":[],"llmCalls":[]}""" },
        { "a failure with an unknown code", """{"status":"failed","result":null,"errorCode":"gremlins","steps":[],"llmCalls":[]}""" },
        { "a failure with a result", """{"status":"failed","result":{"summary":"S"},"errorCode":"model_timeout","steps":[],"llmCalls":[]}""" },
        { "a step of an unknown kind", """{"status":"succeeded","result":{"summary":"S"},"errorCode":null,"steps":[{"kind":"magic","name":"n","summary":"s","durationMs":1}],"llmCalls":[]}""" },
        { "a step name too long", $$"""{"status":"succeeded","result":{"summary":"S"},"errorCode":null,"steps":[{"kind":"model","name":"{{new string('n', 101)}}","summary":"s","durationMs":1}],"llmCalls":[]}""" },
        { "a negative duration", """{"status":"succeeded","result":{"summary":"S"},"errorCode":null,"steps":[{"kind":"model","name":"n","summary":"s","durationMs":-1}],"llmCalls":[]}""" },
        { "negative tokens", """{"status":"succeeded","result":{"summary":"S"},"errorCode":null,"steps":[],"llmCalls":[{"provider":"fake","model":"m","purpose":"p","inputTokens":-1,"outputTokens":0,"latencyMs":0,"attempts":1,"cost":0}]}""" },
        { "no attempt", """{"status":"succeeded","result":{"summary":"S"},"errorCode":null,"steps":[],"llmCalls":[{"provider":"fake","model":"m","purpose":"p","inputTokens":1,"outputTokens":0,"latencyMs":0,"attempts":0,"cost":0}]}""" },
        { "a call with an unknown error", """{"status":"succeeded","result":{"summary":"S"},"errorCode":null,"steps":[],"llmCalls":[{"provider":"fake","model":"m","purpose":"p","inputTokens":1,"outputTokens":0,"latencyMs":0,"attempts":1,"cost":0,"error":"gremlins"}]}""" },
        { "a call with an error that is not a model's", """{"status":"succeeded","result":{"summary":"S"},"errorCode":null,"steps":[],"llmCalls":[{"provider":"fake","model":"m","purpose":"p","inputTokens":1,"outputTokens":0,"latencyMs":0,"attempts":1,"cost":0,"error":"access_denied"}]}""" },
    };

    [Theory]
    [MemberData(nameof(UnusableAnswers))]
    public async Task An_answer_the_api_cannot_use_fails_the_run_and_stores_none_of_it(string answer, string json)
    {
        var stub = new StubAiService
        {
            OnRun = (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                // Each case is wrong in one thing only, so its result is otherwise a valid one.
                Content = new StringContent(
                    json.Replace("""{"summary":"S"}""", JsonSerializer.Serialize(StubAiService.Analysis()), StringComparison.Ordinal),
                    new MediaTypeHeaderValue("application/json")),
            }),
        };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.True(AiRunErrors.InvalidAnswer == run.GetProperty("errorCode").GetString(), answer);
        Assert.Empty(run.GetProperty("steps").EnumerateArray());
        Assert.Empty(run.GetProperty("llmCalls").EnumerateArray());
    }

    [Fact]
    public async Task A_failed_model_call_is_stored_with_its_error_its_attempts_and_what_it_cost()
    {
        static object Call(string? error, int attempts, int tokens, decimal cost) => new
        {
            provider = "anthropic",
            model = "claude-opus-5-6",
            purpose = "analysis",
            inputTokens = tokens,
            outputTokens = 0,
            latencyMs = 1.5,
            attempts,
            cost,
            error,
        };
        var stub = new StubAiService
        {
            OnRun = (_, _) =>
            {
                var answer = StubAiService.Succeeded();
                (answer["status"], answer["result"], answer["errorCode"]) = ("failed", null, "model_unavailable");
                answer["llmCalls"] = new[]
                {
                    Call("model_output_invalid", 1, 1000, 0.004m),
                    // Less than a millionth of a dollar, as a short embedding's.
                    Call(null, 1, 5, 0.0000001m),
                    Call("model_unavailable", 3, 0, 0),
                };
                return Task.FromResult(StubAiService.Answer(answer));
            },
        };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal("model_unavailable", run.GetProperty("errorCode").GetString());
        (string?, int, decimal)[] calls =
            [("model_output_invalid", 1, 0.004m), (null, 1, 0.0000001m), ("model_unavailable", 3, 0)];
        Assert.Equal(calls, run.GetProperty("llmCalls").EnumerateArray().Select(call => (
            call.GetProperty("errorCode").GetString(),
            call.GetProperty("attempts").GetInt32(),
            call.GetProperty("cost").GetDecimal())));
        var usage = run.GetProperty("usage");
        Assert.Equal((3, 2, 1005, 0.0040001m), (
            usage.GetProperty("calls").GetInt32(),
            usage.GetProperty("failedCalls").GetInt32(),
            usage.GetProperty("inputTokens").GetInt32(),
            usage.GetProperty("cost").GetDecimal()));
    }

    public static TheoryData<string, string, object?> InvalidAnalyses() => new()
    {
        { "no summary", "summary", " " },
        { "no intent", "intent", null },
        { "a category that was not offered", "category", "Made up" },
        { "an unknown priority", "priority", "Critical" },
        { "a priority as a number", "priority", 2 },
        { "a blank missing item", "missingInformation", new[] { "" } },
        { "no list of missing information", "missingInformation", null },
        { "an escalation without a reason", "escalation", new { needed = true, reason = (string?)null } },
        { "a reason without an escalation", "escalation", new { needed = false, reason = "Because." } },
        { "a step without text", "resolutionSteps", new[] { new { text = "", citations = Array.Empty<Guid>() } } },
        { "a citation of no source", "resolutionSteps", new[] { new { text = "Do it.", citations = new[] { Guid.NewGuid() } } } },
        { "a blank draft", "draftReply", "" },
        { "a draft too long", "draftReply", new string('x', 2001) },
        { "no word on staff documents", "readStaffDocuments", null },
        { "no word on other tickets", "readOtherTickets", null },
        { "a malformed source", "sources", new[] { new { title = "No ID" } } },
    };

    [Theory]
    [MemberData(nameof(InvalidAnalyses), DisableDiscoveryEnumeration = true)]
    public async Task An_invalid_analysis_is_not_stored(string reason, string field, object? value)
    {
        var stub = new StubAiService
        {
            OnRun = (_, _) =>
            {
                var answer = StubAiService.Succeeded();
                answer["result"] = new Dictionary<string, object?>(StubAiService.Analysis()) { [field] = value };
                return Task.FromResult(StubAiService.Answer(answer));
            },
        };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.True(AiRunErrors.InvalidAnswer == run.GetProperty("errorCode").GetString(), reason);
        Assert.Equal(JsonValueKind.Null, run.GetProperty("result").ValueKind);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_analysis_may_have_no_draft_but_must_say_so(bool says)
    {
        var stub = new StubAiService
        {
            OnRun = (_, _) =>
            {
                var analysis = StubAiService.Analysis();
                analysis["draftReply"] = null;
                if (!says)
                {
                    analysis.Remove("draftReply");
                }

                var answer = StubAiService.Succeeded();
                answer["result"] = analysis;
                return Task.FromResult(StubAiService.Answer(answer));
            },
        };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal(says ? "Succeeded" : "Failed", run.GetProperty("status").GetString());
    }

    [Fact]
    public async Task An_analysis_that_cites_a_missing_document_is_not_stored()
    {
        var stub = new StubAiService
        {
            OnRun = (_, _) =>
            {
                var answer = StubAiService.Succeeded();
                answer["result"] = StubAiService.Analysis(documents: Guid.NewGuid());
                return Task.FromResult(StubAiService.Answer(answer));
            },
        };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal(AiRunErrors.InvalidAnswer, run.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task A_run_the_ai_service_stops_in_time_keeps_its_trace()
    {
        var failed = StubAiService.Succeeded();
        failed["status"] = "failed";
        failed["result"] = null;
        failed["errorCode"] = "timeout";
        var stub = new StubAiService { OnRun = (_, _) => Task.FromResult(StubAiService.Answer(failed)) };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal("timeout", run.GetProperty("errorCode").GetString());
        Assert.Equal(2, run.GetProperty("steps").GetArrayLength());
    }

    [Fact]
    public async Task A_run_the_ai_service_reports_as_failed_keeps_its_trace()
    {
        var failed = StubAiService.Succeeded();
        failed["status"] = "failed";
        failed["result"] = null;
        failed["errorCode"] = "model_output_invalid";
        var stub = new StubAiService { OnRun = (_, _) => Task.FromResult(StubAiService.Answer(failed)) };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal(("Failed", "model_output_invalid"), (run.GetProperty("status").GetString(), run.GetProperty("errorCode").GetString()));
        Assert.Equal("The model's answer did not have the expected shape.", run.GetProperty("error").GetString());
        Assert.Equal(2, run.GetProperty("steps").GetArrayLength());
        Assert.Equal(1, run.GetProperty("usage").GetProperty("calls").GetInt32());
    }

    [Fact]
    public async Task A_run_over_its_time_limit_fails_and_its_token_stops_working()
    {
        string? runToken = null;
        var stub = new StubAiService
        {
            OnRun = async (run, cancellationToken) =>
            {
                runToken = run.RunToken;
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("Unreachable.");
            },
        };
        var (factory, agent, ticket) = await StartAsync(stub, timeoutSeconds: 1);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal(("Failed", AiRunErrors.Timeout), (run.GetProperty("status").GetString(), run.GetProperty("errorCode").GetString()));
        Assert.Equal("The run did not finish within its time limit.", run.GetProperty("error").GetString());
        var elapsed = run.GetProperty("finishedAt").GetDateTimeOffset() - run.GetProperty("startedAt").GetDateTimeOffset();
        Assert.InRange(elapsed, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(10));

        var token = await StoredTokenAsync(factory, run.GetProperty("id").GetGuid());
        Assert.Equal(TimeSpan.FromSeconds(1 + TokenMarginSeconds), token.ExpiresAt - token.CreatedAt);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await GetWithTokenAsync(factory.CreateClient(), $"/api/tickets/{ticket}", runToken!)).StatusCode);
    }

    [Fact]
    public async Task Runs_beyond_the_concurrency_limit_wait_in_the_queue()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new StubAiService
        {
            OnRun = async (_, cancellationToken) =>
            {
                await release.Task.WaitAsync(cancellationToken);
                return StubAiService.Answer(StubAiService.Succeeded());
            },
        };
        var (_, agent, ticket) = await StartAsync(stub, maxConcurrentRuns: 1);

        var first = await StartedAsync(agent, ticket);
        var second = await StartedAsync(agent, ticket);
        await WaitUntilAsync(() => stub.Runs.Count == 1);

        // The second run waits while the first one runs.
        await Task.Delay(TimeSpan.FromSeconds(1), Token);
        Assert.Equal("Running", (await RunAsync(agent, first)).GetProperty("status").GetString());
        Assert.Equal("Queued", (await RunAsync(agent, second)).GetProperty("status").GetString());

        release.SetResult();
        Assert.Equal("Succeeded", (await FinishedAsync(agent, first)).GetProperty("status").GetString());
        Assert.Equal("Succeeded", (await FinishedAsync(agent, second)).GetProperty("status").GetString());
        Assert.Equal(1, stub.MaxRunning);
        Assert.Equal([first, second], stub.Runs.Select(run => run.RunId));
    }

    [Fact]
    public async Task At_startup_runs_left_running_fail_as_interrupted_and_their_tokens_are_revoked()
    {
        // A process that stopped in the middle of a run, with the run's token still valid.
        var (before, agent, ticket) = await StartAsync(new StubAiService(), dispatcher: false);
        var orphan = await AiRunRows.AddAsync(before, agent.Id, ticket, AiRunStatus.Running);
        var queued = await AiRunRows.AddAsync(before, agent.Id, ticket, AiRunStatus.Queued);
        CreatedAccessToken token;
        await using (var scope = before.Services.CreateAsyncScope())
        {
            token = await scope.ServiceProvider.GetRequiredService<AccessTokenService>().CreateDelegatedAsync(
                agent.Id, orphan, [AccessTokenScopes.TicketsRead], TimeSpan.FromMinutes(5), Token);
        }

        await Expect.StatusAsync(HttpStatusCode.OK, await GetWithTokenAsync(before.CreateClient(), $"/api/tickets/{ticket}", token.Token));

        // The next start.
        var stub = new StubAiService();
        var after = Track(new ApiFactory(TestDatabase.ConnectionString, settings: Settings(), aiService: stub));
        var reader = await Person.SignInAsync(after, Roles.SupportAgent, "Cory");

        var interrupted = await FinishedAsync(reader, orphan);
        Assert.Equal(("Failed", AiRunErrors.Interrupted), (interrupted.GetProperty("status").GetString(), interrupted.GetProperty("errorCode").GetString()));
        Assert.Equal("The API stopped while the run was in progress.", interrupted.GetProperty("error").GetString());
        Assert.NotNull((await StoredTokenAsync(after, orphan)).RevokedAt);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await GetWithTokenAsync(after.CreateClient(), $"/api/tickets/{ticket}", token.Token)).StatusCode);

        // A queued run is not lost: it is sent once the process is up.
        Assert.Equal("Succeeded", (await FinishedAsync(reader, queued)).GetProperty("status").GetString());
        Assert.Contains(stub.Runs, run => run.RunId == queued);
        Assert.DoesNotContain(stub.Runs, run => run.RunId == orphan);
    }

    [Fact]
    public async Task A_run_queued_right_after_another_one_ends_does_not_wait_for_the_poll()
    {
        var (_, agent, ticket) = await StartAsync(
            new StubAiService(), extra: new Dictionary<string, string?> { ["AiRuns:PollSeconds"] = "300" });

        // FinishedAsync gives up after 30 s, long before the poll (R-012-2).
        for (var i = 0; i < 4; i++)
        {
            var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));
            Assert.Equal("Succeeded", run.GetProperty("status").GetString());
        }
    }

    [Fact]
    public async Task Stopping_the_api_interrupts_its_runs_and_revokes_their_tokens()
    {
        var started = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new StubAiService
        {
            OnRun = async (run, cancellationToken) =>
            {
                started.TrySetResult(run.RunId);
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("Unreachable.");
            },
        };
        var (factory, agent, ticket) = await StartAsync(stub);
        var id = await StartedAsync(agent, ticket);
        Assert.Equal(id, await started.Task.WaitAsync(TimeSpan.FromSeconds(30), Token));

        _factories.Remove(factory);
        await factory.DisposeAsync();

        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand(
            """
            SELECT r."Status", r."ErrorCode", t."RevokedAt" IS NOT NULL
            FROM "AiRuns" AS r JOIN "AccessTokens" AS t ON t."RunId" = r."Id"
            WHERE r."Id" = $1
            """,
            connection);
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        await using var row = await command.ExecuteReaderAsync(Token);
        Assert.True(await row.ReadAsync(Token));
        Assert.Equal(((int)AiRunStatus.Failed, AiRunErrors.Interrupted, true), (row.GetInt32(0), row.GetString(1), row.GetBoolean(2)));
    }

    [Fact]
    public async Task A_run_that_ended_elsewhere_keeps_that_outcome_and_its_token_is_revoked()
    {
        // With one API process, only another process starting up can end a run that this one is running.
        var logs = new CapturedLogs();
        var started = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stub = new StubAiService
        {
            OnRun = async (run, cancellationToken) =>
            {
                started.TrySetResult(run.RunId);
                await release.Task.WaitAsync(cancellationToken);
                return StubAiService.Answer(StubAiService.Succeeded());
            },
        };
        var (factory, agent, ticket) = await StartAsync(stub, logs: logs);
        var id = await StartedAsync(agent, ticket);
        Assert.Equal(id, await started.Task.WaitAsync(TimeSpan.FromSeconds(30), Token));

        await using (var connection = new NpgsqlConnection(TestDatabase.ConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var command = new NpgsqlCommand(
                """
                UPDATE "AiRuns"
                SET "Status" = 4, "FinishedAt" = GREATEST(now(), "StartedAt"), "ErrorCode" = 'interrupted',
                    "Error" = 'The API stopped while the run was in progress.'
                WHERE "Id" = $1
                """,
                connection);
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Token));
        }

        release.SetResult();
        await WaitUntilAsync(() => logs.Entries.Any(entry => entry.Contains($"AI run {id} had already ended", StringComparison.Ordinal)));

        var run = await RunAsync(agent, id);
        Assert.Equal(("Failed", AiRunErrors.Interrupted), (run.GetProperty("status").GetString(), run.GetProperty("errorCode").GetString()));
        Assert.Equal(0, run.GetProperty("steps").GetArrayLength());
        Assert.Equal(0, run.GetProperty("usage").GetProperty("calls").GetInt32());
        Assert.NotNull((await StoredTokenAsync(factory, id)).RevokedAt);
    }

    [Fact]
    public async Task Secrets_reach_neither_the_stored_run_nor_its_answer_nor_the_logs()
    {
        var logs = new CapturedLogs();
        string? runToken = null;
        var stub = new StubAiService
        {
            OnRun = (run, _) =>
            {
                runToken = run.RunToken;
                return Task.FromResult(StubAiService.Answer(StubAiService.Succeeded()));
            },
        };
        var (factory, agent, ticket) = await StartAsync(stub, logs: logs);

        var id = await StartedAsync(agent, ticket);
        var response = await agent.Client.GetAsync($"/api/ai/runs/{id}", Token);
        await FinishedAsync(agent, id);
        var answer = await (await agent.Client.GetAsync($"/api/ai/runs/{id}", Token)).Content.ReadAsStringAsync(Token);

        Assert.NotNull(runToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // The token's own part, without its prefix, and the service key.
        foreach (var secret in new[] { runToken[4..], ServiceKey })
        {
            Assert.Equal(0, await Rows.ContainingAsync(secret));
            Assert.DoesNotContain(secret, answer, StringComparison.Ordinal);
            Assert.DoesNotContain(logs.Entries, entry => entry.Contains(secret, StringComparison.Ordinal));
        }

        // The capture saw the dispatcher and the client's lines, headers included but redacted.
        Assert.Contains(logs.Entries, entry => entry.Contains($"AI run {id} succeeded.", StringComparison.Ordinal));
        Assert.Contains(logs.Entries, entry => entry.Contains("System.Net.Http.HttpClient.AiServiceClient", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_answer_that_repeats_a_credential_is_refused_and_not_stored()
    {
        var stub = new StubAiService
        {
            OnRun = (run, _) =>
            {
                var answer = StubAiService.Succeeded($"Your token is {run.RunToken}, and the key is {ServiceKey}.");
                return Task.FromResult(StubAiService.Answer(answer));
            },
        };
        var (_, agent, ticket) = await StartAsync(stub);

        var run = await FinishedAsync(agent, await StartedAsync(agent, ticket));

        Assert.Equal(AiRunErrors.InvalidAnswer, run.GetProperty("errorCode").GetString());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("result").ValueKind);
        var token = Assert.Single(stub.Runs).RunToken!;
        Assert.Equal(0, await Rows.ContainingAsync(token[4..]));
        Assert.Equal(0, await Rows.ContainingAsync(ServiceKey));
    }

    [Fact]
    public async Task Starting_runs_is_limited_per_user()
    {
        var (factory, agent, ticket) = await StartAsync(
            new StubAiService(), dispatcher: false, extra: new() { ["RateLimiting:AiRunsPerMinute"] = "2" });
        var colleague = await Person.SignInAsync(factory, Roles.SupportAgent, "Cory");

        await StartedAsync(agent, ticket);
        await StartedAsync(agent, ticket);
        var refused = await agent.SendAsync(HttpMethod.Post, $"/api/tickets/{ticket}/ai/runs", new { kind = "Analyze" });

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        await StartedAsync(colleague, ticket);
    }

    [Fact]
    public async Task A_succeeded_run_without_an_end_is_refused()
    {
        // A check whose result is NULL passes, so the end is tested for NULL before it is compared (R-007-2).
        var (factory, agent, ticket) = await StartAsync(new StubAiService(), dispatcher: false);
        await using var scope = factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = DateTimeOffset.UtcNow;
        database.AiRuns.Add(new AiRun
        {
            Id = Guid.CreateVersion7(now),
            Kind = AiRunKind.Analyze,
            Status = AiRunStatus.Succeeded,
            TicketId = ticket,
            RequestedById = agent.Id,
            CreatedAt = now,
            StartedAt = now,
            Result = """{"summary":"It never ended."}""",
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync(Token));
        var refused = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal((PostgresErrorCodes.CheckViolation, "CK_AiRuns_Lifecycle"), (refused.SqlState, refused.ConstraintName));
    }

    [Fact]
    public async Task A_run_left_queued_by_an_earlier_test_never_reaches_the_next_one()
    {
        // R-007-1: a test with the dispatcher off leaves a queued run behind, as Starting_runs_is_limited_per_user does.
        var (earlier, earlierAgent, earlierTicket) = await StartAsync(new StubAiService(), dispatcher: false);
        var leftover = await StartedAsync(earlierAgent, earlierTicket);
        _factories.Remove(earlier);
        await earlier.DisposeAsync();

        // The next test's dispatcher takes the oldest queued run first: only its own run may be there.
        var stub = new StubAiService();
        var (factory, agent, ticket) = await StartAsync(stub);
        var own = await StartedAsync(agent, ticket);

        Assert.Equal("Succeeded", (await FinishedAsync(agent, own)).GetProperty("status").GetString());
        Assert.Equal([own], stub.Runs.Select(run => run.RunId));
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<AppDbContext>().AiRuns.AnyAsync(r => r.Id == leftover, Token));
    }

    [Fact]
    public async Task A_database_that_does_not_answer_at_startup_does_not_stop_the_api()
    {
        var connectionString = "Host=127.0.0.1;Port=1;Database=ticketflow_test;Username=nobody;Password=unused;Timeout=2";
        var factory = Track(new ApiFactory(connectionString, settings: Settings(), aiService: new StubAiService()));
        var client = factory.CreateClient();

        // The dispatcher keeps trying in the background; the API keeps answering.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/api/health", Token)).StatusCode);
            await Task.Delay(TimeSpan.FromSeconds(1), Token);
        }
    }

    private static Dictionary<string, string?> Settings(
        bool dispatcher = true,
        string? baseUrl = "http://ai.test",
        int timeoutSeconds = TimeoutSeconds,
        int maxConcurrentRuns = 1) => new()
        {
            ["AiRuns:DispatcherEnabled"] = dispatcher ? "true" : "false",
            ["AiRuns:TimeoutSeconds"] = timeoutSeconds.ToString(),
            ["AiRuns:TokenMarginSeconds"] = TokenMarginSeconds.ToString(),
            ["AiRuns:MaxConcurrentRuns"] = maxConcurrentRuns.ToString(),
            ["AiRuns:PollSeconds"] = "1",
            ["AiService:BaseUrl"] = baseUrl,
            ["AiService:ServiceKey"] = ServiceKey,
        };

    private static Task<HttpResponseMessage> GetWithTokenAsync(HttpClient client, string url, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request, Token);
    }

    private static async Task<Guid> StartedAsync(Person person, Guid ticket)
    {
        var response = await person.SendAsync(HttpMethod.Post, $"/api/tickets/{ticket}/ai/runs", new { kind = "Analyze" });
        return (await Expect.StatusAsync(HttpStatusCode.Accepted, response)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> RunAsync(Person person, Guid id) =>
        await Expect.StatusAsync(HttpStatusCode.OK, await person.Client.GetAsync($"/api/ai/runs/{id}", Token));

    /// <summary>Reads the run until it is over.</summary>
    private static async Task<JsonElement> FinishedAsync(Person person, Guid id)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var run = await RunAsync(person, id);
            if (run.GetProperty("status").GetString() is "Succeeded" or "Failed")
            {
                return run;
            }

            Assert.True(DateTime.UtcNow < deadline, $"Run {id} is still {run.GetProperty("status")} after 30 s.");
            await Task.Delay(50, Token);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "The condition never held.");
            await Task.Delay(50, Token);
        }
    }

    private static async Task<AccessToken> StoredTokenAsync(ApiFactory factory, Guid runId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessTokens
            .AsNoTracking()
            .SingleAsync(t => t.RunId == runId, Token);
    }

    private ApiFactory Track(ApiFactory factory)
    {
        _factories.Add(factory);
        return factory;
    }

    /// <summary>
    /// A server with an agent signed in and a ticket opened by a requester. It starts from an empty queue: the
    /// dispatcher takes the oldest queued run first, so a run left queued by an earlier test, or by an earlier run of
    /// the suite, would reach this test's stub before its own (R-007-1). Every test here calls it before it queues
    /// anything, and the collection runs alone, so no other test's run is touched.
    /// </summary>
    private async Task<(ApiFactory Factory, Person Agent, Guid Ticket)> StartAsync(
        StubAiService? stub,
        bool dispatcher = true,
        string baseUrl = "http://ai.test",
        int timeoutSeconds = TimeoutSeconds,
        int maxConcurrentRuns = 1,
        CapturedLogs? logs = null,
        Dictionary<string, string?>? extra = null)
    {
        await DeleteQueuedRunsAsync();
        var settings = Settings(dispatcher, baseUrl, timeoutSeconds, maxConcurrentRuns);
        foreach (var (key, value) in extra ?? [])
        {
            settings[key] = value;
        }

        var factory = Track(new ApiFactory(TestDatabase.ConnectionString, logs: logs, settings: settings, aiService: stub));
        var agent = await Person.SignInAsync(factory, Roles.SupportAgent, "Alex");
        var requester = await Person.SignInAsync(factory, Roles.Requester, "Rita");
        return (factory, agent, await requester.OpenTicketAsync());
    }

    /// <summary>A queued run has no token, steps or model calls yet, so it goes alone.</summary>
    private static async Task DeleteQueuedRunsAsync()
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand("""DELETE FROM "AiRuns" WHERE "Status" = $1""", connection);
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = (int)AiRunStatus.Queued });
        await command.ExecuteNonQueryAsync(Token);
    }
}
