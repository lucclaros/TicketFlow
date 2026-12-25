using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The numbers of the AI runs (P5.4). They count everyone's runs in the shared database, so these tests live in a
/// month of the past that no other test uses, and empty it before and after.
/// </summary>
[Collection(nameof(AiRunTests))]
public sealed class AiMetricsTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2003, 3, 31, 12, 0, 0, TimeSpan.Zero);

    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString, clock: new FixedClock(Now));
    private Person _agent = null!;
    private Guid _ticket;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await EmptyAsync();
        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex");
        _ticket = await requester.OpenTicketAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await EmptyAsync();
    }

    [Fact]
    public async Task Without_runs_every_number_is_zero_and_no_time_is_invented()
    {
        var metrics = await MetricsAsync(_agent);

        Assert.Equal(Now.AddDays(-30), metrics.GetProperty("since").GetDateTimeOffset());
        Assert.Equal(
            [("Analyze", 0, 0, 0, null, null), ("Answer", 0, 0, 0, null, null), ("Triage", 0, 0, 0, null, null)],
            Kinds(metrics));
        Assert.Equal((0, 0), (Number(metrics, "abstained"), Number(metrics, "simulatedRuns")));
        Assert.Equal((0, 0, 0, 0, 0), Proposals(metrics));
        Assert.Empty(metrics.GetProperty("models").EnumerateArray());
    }

    [Fact]
    public async Task Runs_are_counted_by_kind_and_status_with_the_times_of_those_that_succeeded()
    {
        await StoreAsync(
            Run(AiRunKind.Analyze, AiRunStatus.Succeeded, seconds: 1),
            Run(AiRunKind.Analyze, AiRunStatus.Succeeded, seconds: 2),
            Run(AiRunKind.Analyze, AiRunStatus.Succeeded, seconds: 11),
            // It took long to fail, which is no measure of an analysis.
            Run(AiRunKind.Analyze, AiRunStatus.Failed, seconds: 120),
            Run(AiRunKind.Triage, AiRunStatus.Queued),
            Run(AiRunKind.Triage, AiRunStatus.Running),
            // The first instant of the 30 days counts, and the one before it does not.
            Run(AiRunKind.Triage, AiRunStatus.Failed, createdAt: Now.AddDays(-30)),
            Run(AiRunKind.Triage, AiRunStatus.Failed, createdAt: Now.AddDays(-30).AddMilliseconds(-1)));

        var metrics = await MetricsAsync(_agent);

        // Between 2 and 11 seconds, at 90% of the way: 2 + 0.9 * 9.
        Assert.Equal(
            [("Analyze", 0, 3, 1, 2000, 10100), ("Answer", 0, 0, 0, null, null), ("Triage", 2, 0, 1, null, null)],
            Kinds(metrics));
    }

    [Fact]
    public async Task Abstentions_are_the_answers_without_sources_of_everyone_and_carry_no_question()
    {
        const string Secret = "Whose salary is this?";
        await StoreAsync(
            Run(AiRunKind.Answer, AiRunStatus.Succeeded, result: """{"answerable":true}""", question: Secret),
            Run(AiRunKind.Answer, AiRunStatus.Succeeded, result: """{"answerable":false,"reason":"no_sources"}""", question: Secret),
            Run(AiRunKind.Answer, AiRunStatus.Failed, question: Secret),
            // Only answers can abstain.
            Run(AiRunKind.Analyze, AiRunStatus.Succeeded, result: """{"answerable":false}"""));
        var colleague = await Person.SignInAsync(_factory, Roles.Administrator, "Cory");

        var metrics = await MetricsAsync(colleague);

        Assert.Equal(1, Number(metrics, "abstained"));
        Assert.Contains(("Answer", 0, 2, 1, 1000, 1000), Kinds(metrics));
        Assert.DoesNotContain("salary", metrics.GetRawText());
    }

    [Fact]
    public async Task A_pending_proposal_counts_as_what_approving_it_would_find()
    {
        var version = await _agent.VersionAsync(_ticket);
        var current = Run(AiRunKind.Triage, AiRunStatus.Succeeded, version: version);
        var outdated = Run(AiRunKind.Triage, AiRunStatus.Succeeded, version: (long)version - 1);
        await StoreAsync(current, outdated);
        await StoreAsync(
            Proposal(current, 0, ActionProposalStatus.Pending),
            Proposal(current, 1, ActionProposalStatus.Pending, expiresAt: Now),
            Proposal(current, 2, ActionProposalStatus.Executed),
            Proposal(current, 3, ActionProposalStatus.Rejected),
            Proposal(current, 4, ActionProposalStatus.Rejected),
            Proposal(outdated, 0, ActionProposalStatus.Pending),
            Proposal(outdated, 1, ActionProposalStatus.Stale),
            // Decided before the ticket changed: it stays executed.
            Proposal(outdated, 2, ActionProposalStatus.Executed));

        var metrics = await MetricsAsync(_agent);

        Assert.Equal((1, 2, 2, 2, 1), Proposals(metrics));
    }

    [Fact]
    public async Task Model_calls_add_up_by_model_and_simulated_runs_are_told_apart()
    {
        var real = Run(AiRunKind.Analyze, AiRunStatus.Succeeded);
        var simulated = Run(AiRunKind.Analyze, AiRunStatus.Succeeded);
        var old = Run(AiRunKind.Analyze, AiRunStatus.Succeeded, createdAt: Now.AddDays(-31));
        await StoreAsync(real, simulated, old);
        await StoreAsync(
            // More than an int can add.
            Call(real, 0, "ollama", "qwen3:1.7b", int.MaxValue, 10, 0.5m),
            Call(real, 1, "ollama", "qwen3:1.7b", 1, 5, 0.25m, error: "model_input_too_long"),
            Call(real, 2, "ollama", "nomic-embed-text", 7, 0, 0),
            Call(simulated, 0, "fake", "fake-chat", 30, 8, 0),
            Call(simulated, 1, "fake", "fake-chat", 30, 8, 0),
            Call(simulated, 2, "fake", "fake-chat", 30, 8, 0),
            Call(old, 0, "fake", "fake-chat", 30, 8, 0));

        var metrics = await MetricsAsync(_agent);

        Assert.Equal(
            [
                ("fake", "fake-chat", 3, 0, 90L, 24L, 0m),
                ("ollama", "qwen3:1.7b", 2, 1, 2147483648L, 15L, 0.75m),
                ("ollama", "nomic-embed-text", 1, 0, 7L, 0L, 0m),
            ],
            metrics.GetProperty("models").EnumerateArray().Select(m => (
                m.GetProperty("provider").GetString()!,
                m.GetProperty("model").GetString()!,
                Number(m, "calls"),
                Number(m, "failedCalls"),
                m.GetProperty("inputTokens").GetInt64(),
                m.GetProperty("outputTokens").GetInt64(),
                m.GetProperty("cost").GetDecimal())));
        Assert.Equal(1, Number(metrics, "simulatedRuns"));
    }

    [Fact]
    public async Task Only_support_staff_can_read_them()
    {
        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rory");
        await Expect.StatusAsync(HttpStatusCode.Forbidden, await requester.Client.GetAsync("/api/ai/metrics", Token));

        using var anonymous = _factory.CreateClient();
        await Expect.StatusAsync(HttpStatusCode.Unauthorized, await anonymous.GetAsync("/api/ai/metrics", Token));
    }

    private AiRun Run(
        AiRunKind kind,
        AiRunStatus status,
        double seconds = 1,
        DateTimeOffset? createdAt = null,
        string result = "{}",
        string question = "Which port?",
        long? version = null)
    {
        var created = createdAt ?? Now.AddDays(-1);
        // It waited in the queue, which is not part of its time.
        var started = created.AddSeconds(30);
        return new AiRun
        {
            Id = Guid.CreateVersion7(created),
            Kind = kind,
            Status = status,
            TicketId = kind == AiRunKind.Answer ? null : _ticket,
            Question = kind == AiRunKind.Answer ? question : null,
            RequestedById = _agent.Id,
            CreatedAt = created,
            StartedAt = status == AiRunStatus.Queued ? null : started,
            FinishedAt = status is AiRunStatus.Succeeded or AiRunStatus.Failed ? started.AddSeconds(seconds) : null,
            Result = status == AiRunStatus.Succeeded ? result : null,
            ErrorCode = status == AiRunStatus.Failed ? AiRunErrors.Internal : null,
            Error = status == AiRunStatus.Failed ? AiRunErrors.Describe(AiRunErrors.Internal) : null,
            TicketVersion = version,
        };
    }

    private ActionProposal Proposal(
        AiRun run, int ordinal, ActionProposalStatus status, DateTimeOffset? expiresAt = null)
    {
        var decided = status is ActionProposalStatus.Executed or ActionProposalStatus.Rejected;
        return new ActionProposal
        {
            Id = Guid.CreateVersion7(run.CreatedAt),
            RunId = run.Id,
            Ordinal = ordinal,
            Kind = ActionProposalKind.InternalNote,
            Payload = """{"body":"A note."}""",
            Rationale = "A test.",
            Status = status,
            CreatedAt = run.CreatedAt,
            ExpiresAt = expiresAt ?? Now.AddHours(1),
            DecidedById = decided ? _agent.Id : null,
            DecidedAt = decided ? run.CreatedAt : null,
        };
    }

    private static LlmCall Call(
        AiRun run, int ordinal, string provider, string model, int input, int output, decimal cost,
        string? error = null) => new()
        {
            Id = Guid.CreateVersion7(run.CreatedAt),
            RunId = run.Id,
            Ordinal = ordinal,
            Provider = provider,
            Model = model,
            Purpose = "test",
            InputTokens = input,
            OutputTokens = output,
            LatencyMs = 1,
            Attempts = 1,
            Cost = cost,
            ErrorCode = error,
        };

    private async Task StoreAsync(params object[] rows)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        database.AddRange(rows);
        await database.SaveChangesAsync(Token);
    }

    private static Task EmptyAsync() => Sql.ExecuteAsync(
        """
        DELETE FROM "ActionProposals" WHERE "RunId" IN (SELECT "Id" FROM "AiRuns" WHERE "CreatedAt" < '2004-01-01Z');
        DELETE FROM "AiRuns" WHERE "CreatedAt" < '2004-01-01Z';
        """);

    private static async Task<JsonElement> MetricsAsync(Person person) => await Expect.StatusAsync(
        HttpStatusCode.OK, await person.Client.GetAsync("/api/ai/metrics", Token));

    private static int Number(JsonElement element, string name) => element.GetProperty(name).GetInt32();

    private static IEnumerable<(string, int, int, int, double?, double?)> Kinds(JsonElement metrics) =>
        metrics.GetProperty("kinds").EnumerateArray().Select(k => (
            k.GetProperty("kind").GetString()!,
            Number(k, "unfinished"),
            Number(k, "succeeded"),
            Number(k, "failed"),
            Milliseconds(k, "p50Ms"),
            Milliseconds(k, "p95Ms")));

    private static double? Milliseconds(JsonElement kind, string name) =>
        kind.GetProperty(name) is { ValueKind: JsonValueKind.Number } value ? Math.Round(value.GetDouble(), 3) : null;

    private static (int, int, int, int, int) Proposals(JsonElement metrics)
    {
        var p = metrics.GetProperty("proposals");
        return (Number(p, "pending"), Number(p, "executed"), Number(p, "rejected"), Number(p, "stale"), Number(p, "expired"));
    }
}
