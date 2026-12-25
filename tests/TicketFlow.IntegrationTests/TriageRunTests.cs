using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>What the API sends a triage run (P5.2), and what it accepts as its result, with a stub AI service.
/// What it proposes is in <see cref="ProposalTests"/>.</summary>
[Collection(nameof(AiRunTests))]
public sealed class TriageRunTests : IAsyncLifetime
{
    private readonly StubAiService _stub = new();
    private ApiFactory _factory = null!;
    private Person _agent = null!;
    private Guid _ticket;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await Sql.ExecuteAsync("""DELETE FROM "AiRuns" WHERE "Status" = 1""");
        _factory = new ApiFactory(
            TestDatabase.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["AiRuns:DispatcherEnabled"] = "true",
                ["AiRuns:PollSeconds"] = "1",
                ["AiService:BaseUrl"] = "http://ai.test",
                ["AiService:ServiceKey"] = "triage-test-service-key-0123456789-abcdefgh",
            },
            aiService: _stub);
        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex");
        _ticket = await requester.OpenTicketAsync();
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task The_agent_gets_its_tools_and_who_can_work_without_names()
    {
        var run = await RunAsync(StubAiService.Triage());

        Assert.Equal(("Succeeded", "Triage"), (Text(run, "status"), Text(run, "kind")));
        Assert.Equal("The printer jams. It is a device, so I propose Hardware.", Text(run.GetProperty("result"), "summary"));
        Assert.Empty(run.GetProperty("proposals").EnumerateArray());

        var received = Assert.Single(_stub.Runs);
        Assert.Equal("triage", Text(received.Body, "kind"));
        Assert.Equal(_ticket, received.TicketId);
        Assert.Contains("Hardware", received.Body.GetProperty("categories").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(
            TriageTools.For(Roles.SupportAgent),
            received.Body.GetProperty("tools").EnumerateArray().Select(t => t.GetString()));

        var assignees = received.Body.GetProperty("assignees").EnumerateArray().ToArray();
        Assert.InRange(assignees.Length, 1, TriageTools.MaxAssignees);
        Assert.Equal(
            (_agent.Id, 1, true),
            (assignees[0].GetProperty("id").GetGuid(), assignees[0].GetProperty("openTickets").GetInt32(),
                assignees[0].GetProperty("startedRun").GetBoolean()));
        Assert.All(assignees, a => Assert.Equal(["id", "openTickets", "startedRun"], a.EnumerateObject().Select(p => p.Name)));
        Assert.All(assignees[1..], a => Assert.False(a.GetProperty("startedRun").GetBoolean()));
        Assert.DoesNotContain("Alex", received.Body.GetRawText());

        // The token reads tickets, and nothing else.
        await using var scope = _factory.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessTokens
            .SingleAsync(t => t.RunId == received.RunId, Token);
        Assert.Equal([AccessTokenScopes.TicketsRead], token.Scopes);
    }

    [Fact]
    public async Task The_history_of_every_ticket_has_the_run_and_no_question_of_someone_else()
    {
        var run = await RunAsync(StubAiService.Triage());
        var question = $"Whose is this? {Guid.NewGuid()}";
        await Expect.StatusAsync(
            HttpStatusCode.Accepted, await _agent.SendAsync(HttpMethod.Post, "/api/kb/answers", new { question }));
        var colleague = await Person.SignInAsync(_factory, Roles.SupportAgent, "Cory");

        var own = await ListAsync(_agent);
        var theirs = await ListAsync(colleague);

        Assert.Equal((question, "Answer"), (Text(own[0], "question"), Text(own[0], "kind")));
        Assert.Equal(JsonValueKind.Null, own[0].GetProperty("ticketId").ValueKind);
        foreach (var list in new[] { own, theirs })
        {
            var item = Assert.Single(list, r => Text(r, "id") == Text(run, "id"));
            Assert.Equal(_ticket, item.GetProperty("ticketId").GetGuid());
            Assert.True(item.GetProperty("ticketNumber").GetInt32() > 0);
            Assert.Equal("Alex", Text(item, "requestedByName"));
        }

        Assert.DoesNotContain(theirs, r => Text(r, "question") == question);

        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rory");
        await Expect.StatusAsync(HttpStatusCode.Forbidden, await requester.Client.GetAsync("/api/ai/runs", Token));

        async Task<JsonElement[]> ListAsync(Person person) => [.. (await Expect.StatusAsync(
            HttpStatusCode.OK, await person.Client.GetAsync("/api/ai/runs", Token))).EnumerateArray()];
    }

    [Theory]
    [InlineData("model_calls")]
    [InlineData("time")]
    public async Task An_agent_stopped_by_a_limit_can_still_succeed(string limit)
    {
        var result = StubAiService.Triage();
        (result["summary"], result["stopped"]) = (null, limit);

        var run = await RunAsync(result);

        Assert.Equal("Succeeded", Text(run, "status"));
        Assert.Equal(limit, Text(run.GetProperty("result"), "stopped"));
    }

    [Fact]
    public async Task An_agent_that_proposed_nothing_before_a_limit_fails_with_its_own_code()
    {
        var run = await RunAsync(null, "agent_limit_reached");

        Assert.Equal(("Failed", "agent_limit_reached"), (Text(run, "status"), Text(run, "errorCode")));
        Assert.Equal("The agent reached one of its limits before it proposed anything.", Text(run, "error"));
    }

    [Theory]
    [InlineData("summary", null)]
    [InlineData("summary", " ")]
    [InlineData("stopped", "tired")]
    [InlineData("stopped", "time")] // A stopped agent has no summary.
    [InlineData("readStaffDocuments", null)]
    [InlineData("readOtherTickets", null)]
    [InlineData("sources", null)]
    public async Task A_result_of_another_shape_fails_the_run(string field, object? value)
    {
        var result = StubAiService.Triage();
        result[field] = value;

        var run = await RunAsync(result);

        Assert.Equal(("Failed", AiRunErrors.InvalidAnswer), (Text(run, "status"), Text(run, "errorCode")));
    }

    private async Task<JsonElement> RunAsync(Dictionary<string, object?>? result, string? errorCode = null)
    {
        _stub.OnRun = (_, _) =>
        {
            var answer = StubAiService.Succeeded();
            (answer["result"], answer["errorCode"]) = (result, errorCode);
            answer["status"] = errorCode is null ? "succeeded" : "failed";
            return Task.FromResult(StubAiService.Answer(answer));
        };

        var started = await Expect.StatusAsync(
            HttpStatusCode.Accepted,
            await _agent.SendAsync(HttpMethod.Post, $"/api/tickets/{_ticket}/ai/runs", new { kind = "Triage" }));
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var run = await Expect.StatusAsync(
                HttpStatusCode.OK,
                await _agent.Client.GetAsync($"/api/ai/runs/{started.GetProperty("id").GetGuid()}", Token));
            if (Text(run, "status") is "Succeeded" or "Failed")
            {
                return run;
            }

            Assert.True(DateTime.UtcNow < deadline, "The run did not end in 30 s.");
            await Task.Delay(50, Token);
        }
    }

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();
}
