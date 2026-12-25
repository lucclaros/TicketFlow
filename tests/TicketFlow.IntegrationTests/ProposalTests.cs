using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>What a run proposes, and what a person's decision does (AD-07), against a stub AI service.</summary>
[Collection(nameof(AiRunTests))]
public sealed class ProposalTests : IAsyncLifetime
{
    private const string ServiceKey = "proposal-test-service-key-0123456789-abcdefgh";
    private const string Why = "The printer is a device.";

    private readonly StubAiService _stub = new();
    private ApiFactory _factory = null!;
    private Person _requester = null!;
    private Person _agent = null!;
    private Person _colleague = null!;
    private Person _admin = null!;
    private Guid _ticket;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        // The dispatcher takes the oldest queued run first, so one left by another test must not be there.
        await Sql.ExecuteAsync("""DELETE FROM "AiRuns" WHERE "Status" = 1""");
        _factory = new ApiFactory(
            TestDatabase.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["AiRuns:DispatcherEnabled"] = "true",
                ["AiRuns:PollSeconds"] = "1",
                ["AiService:BaseUrl"] = "http://ai.test",
                ["AiService:ServiceKey"] = ServiceKey,
            },
            aiService: _stub);
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex");
        _colleague = await Person.SignInAsync(_factory, Roles.SupportAgent, "Cory");
        _admin = await Person.SignInAsync(_factory, Roles.Administrator, "Ada");
        _ticket = await _requester.OpenTicketAsync();
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Each_kind_executes_the_ordinary_operation_as_the_approver()
    {
        var run = await RunAsync(
            Classify("Hardware", "High"),
            Proposal("assign", new { assigneeId = _colleague.Id }),
            Proposal("status", new { status = "InProgress" }),
            Proposal("internal_note", new { body = " Known fault. " }),
            Proposal("escalate", new { reason = "Many people." }));

        var proposals = Proposals(run);
        Assert.Equal(["Classify", "Assign", "Status", "InternalNote", "Escalate"], proposals.Select(p => Text(p, "kind")));
        Assert.All(proposals, p => Assert.Equal(("Pending", Why), (Text(p, "status"), Text(p, "rationale"))));
        Assert.Equal(
            """{"categoryId":1,"category":"Hardware","priority":"High"}""",
            proposals[0].GetProperty("payload").GetRawText());
        Assert.Equal("Cory", Text(proposals[1].GetProperty("payload"), "assigneeName"));
        // Nothing happens until somebody decides.
        Assert.Equal("Software", Text((await _agent.TicketAsync(_ticket)).GetProperty("category"), "name"));

        // All five are approved, one after the other: the run follows the versions that they leave.
        foreach (var proposal in proposals)
        {
            var approved = await Expect.StatusAsync(HttpStatusCode.OK, await ApproveAsync(_admin, proposal));
            Assert.Equal("Executed", Text(approved.GetProperty("proposal"), "status"));
            Assert.Equal("Ada", Text(approved.GetProperty("proposal"), "decidedByName"));
            Assert.Equal(
                await _admin.VersionAsync(_ticket), approved.GetProperty("ticket").GetProperty("version").GetUInt32());
        }

        var ticket = await _admin.TicketAsync(_ticket);
        Assert.Equal(
            ("Hardware", "Urgent", "Cory", "InProgress"),
            (Text(ticket.GetProperty("category"), "name"), Text(ticket, "priority"), Text(ticket, "assigneeName"),
                Text(ticket, "status")));
        var notes = await Expect.StatusAsync(
            HttpStatusCode.OK, await _admin.Client.GetAsync($"/api/tickets/{_ticket}/internal-notes", Token));
        Assert.Equal(
            [("Ada", "Known fault."), ("Ada", "Escalated: Many people.")],
            notes.EnumerateArray().Select(n => (Text(n, "authorName")!, Text(n, "body")!)));
        // The approver signs them, and support staff can see that the AI wrote them (R-016-1).
        Assert.All(notes.EnumerateArray(), n => Assert.Equal(
            run.GetProperty("id").GetGuid(), n.GetProperty("aiRunId").GetGuid()));
        var own = await Expect.StatusAsync(
            HttpStatusCode.Created,
            await _admin.SendAsync(HttpMethod.Post, $"/api/tickets/{_ticket}/internal-notes", new { body = "Mine." }));
        Assert.False(own.TryGetProperty("aiRunId", out _));

        // The history has the approver as the author, and the run as the origin of what it suggested.
        var history = await _admin.HistoryAsync(_ticket);
        var suggested = history.Where(h => h.TryGetProperty("aiRunId", out _)).ToArray();
        Assert.Equal(
            ["CategoryChanged", "PriorityChanged", "AssigneeChanged", "StatusChanged", "PriorityChanged"],
            suggested.Select(h => Text(h, "eventType")));
        Assert.All(suggested, h => Assert.Equal(
            ("Ada", run.GetProperty("id").GetGuid()), (Text(h, "actorName"), h.GetProperty("aiRunId").GetGuid())));
        Assert.Equal(2, history.Length - suggested.Length);
    }

    [Fact]
    public async Task A_requester_never_learns_that_the_ai_took_part()
    {
        var run = await RunAsync(Classify("Hardware", "High"));
        var proposal = Assert.Single(Proposals(run));
        string[] urls = [$"/api/tickets/{_ticket}", $"/api/tickets/{_ticket}/history", $"/api/tickets/{_ticket}/comments", "/api/tickets?page=1"];
        await Expect.StatusAsync(HttpStatusCode.OK, await ApproveAsync(_agent, proposal));

        foreach (var url in urls)
        {
            var body = await _requester.Client.GetStringAsync(url, Token);
            Assert.DoesNotContain(run.GetProperty("id").GetString()!, body);
            Assert.DoesNotContain(proposal.GetProperty("id").GetString()!, body);
            Assert.DoesNotContain("aiRun", body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("proposal", body, StringComparison.OrdinalIgnoreCase);
        }

        // Nor by trying: a proposal that exists and one that does not give the same answer.
        foreach (var id in new[] { proposal.GetProperty("id").GetGuid(), Guid.NewGuid() })
        {
            foreach (var decision in new[] { "approve", "reject" })
            {
                var response = await DecideAsync(_requester, id, decision);
                var problem = await Expect.StatusAsync(HttpStatusCode.Forbidden, response);
                Assert.Equal("Forbidden", Text(problem, "title"));
                Assert.False(problem.TryGetProperty("code", out _));
            }
        }

        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "proposal_not_found", await DecideAsync(_agent, Guid.NewGuid(), "approve"));
    }

    [Fact]
    public async Task Ten_approvals_at_once_execute_it_once()
    {
        var proposal = Assert.Single(Proposals(await RunAsync(Proposal("internal_note", new { body = "Once." }))));

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 10).Select(i => ApproveAsync(i % 2 == 0 ? _agent : _admin, proposal)));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        foreach (var refused in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
        {
            await Expect.ProblemAsync(HttpStatusCode.Conflict, "proposal_decided", refused);
        }

        Assert.Equal(1, await CountNotesAsync());
    }

    [Fact]
    public async Task Approving_and_rejecting_at_once_leave_one_decision()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var before = await CountNotesAsync();
            var run = await RunAsync(Proposal("internal_note", new { body = $"Attempt {attempt}." }));
            var proposal = Assert.Single(Proposals(run));

            var responses = await Task.WhenAll(ApproveAsync(_agent, proposal), RejectAsync(_admin, proposal));

            var status = Text(Assert.Single(Proposals(await ReadRunAsync(run))), "status");
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.Equal(responses[0].IsSuccessStatusCode ? "Executed" : "Rejected", status);
            Assert.Equal(before + (status == "Executed" ? 1 : 0), await CountNotesAsync());
        }
    }

    [Fact]
    public async Task Two_proposals_of_a_run_approved_at_once_both_execute()
    {
        var proposals = Proposals(await RunAsync(
            Classify("Hardware", "High"), Proposal("status", new { status = "InProgress" })));

        var responses = await Task.WhenAll(ApproveAsync(_agent, proposals[0]), ApproveAsync(_admin, proposals[1]));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var ticket = await _agent.TicketAsync(_ticket);
        Assert.Equal(("High", "InProgress"), (Text(ticket, "priority"), Text(ticket, "status")));
    }

    [Fact]
    public async Task A_change_by_someone_else_makes_the_rest_stale()
    {
        var run = await RunAsync(
            Classify("Hardware", "High"), Proposal("internal_note", new { body = "Late." }), Classify("Network", "Low"));
        var proposals = Proposals(run);
        await Expect.StatusAsync(HttpStatusCode.OK, await ApproveAsync(_agent, proposals[0]));
        await Expect.StatusAsync(HttpStatusCode.Created, await _requester.CommentAsync(_ticket, "One more thing."));
        var before = await _agent.TicketAsync(_ticket);

        // The person sees it before trying.
        Assert.Equal(["Executed", "Stale", "Stale"], Proposals(await ReadRunAsync(run)).Select(p => Text(p, "status")));
        foreach (var late in proposals[1..])
        {
            await Expect.ProblemAsync(HttpStatusCode.Conflict, "proposal_stale", await ApproveAsync(_agent, late));
        }

        Assert.Equal(before.GetRawText(), (await _agent.TicketAsync(_ticket)).GetRawText());
        Assert.Equal(0, await CountNotesAsync());
        // And it stays that way.
        await Expect.ProblemAsync(HttpStatusCode.Conflict, "proposal_stale", await RejectAsync(_agent, proposals[1]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_change_that_collides_with_an_approval_lets_only_one_through(bool approvalFirst)
    {
        var proposal = Assert.Single(Proposals(await RunAsync(Classify("Hardware", "High"))));
        var version = await _admin.VersionAsync(_ticket);
        Task<HttpResponseMessage> Approve() => ApproveAsync(_agent, proposal);
        Task<HttpResponseMessage> Change() => _admin.ClassifyAsync(_ticket, 3, "Low", version);

        var responses = await Race.OnTicketAsync(
            _ticket, approvalFirst ? Approve : Change, approvalFirst ? Change : Approve);

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        var refused = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var code = Text(await Expect.StatusAsync(HttpStatusCode.Conflict, refused), "code");
        var priority = Text(await _agent.TicketAsync(_ticket), "priority");
        Assert.Equal(priority == "High" ? "version_conflict" : "proposal_stale", code);
        Assert.Contains(priority, new[] { "High", "Low" });
    }

    [Fact]
    public async Task The_approvers_permissions_apply_and_not_the_run_owners()
    {
        // Alex has the ticket and starts the run. Cory cannot classify it, whoever asked for the run.
        var run = await RunAsync(Classify("Hardware", "High"));
        var proposal = Assert.Single(Proposals(run));

        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "action_not_allowed", await ApproveAsync(_colleague, proposal));

        // It is still there for someone who can.
        Assert.Equal("Pending", Text(Assert.Single(Proposals(await ReadRunAsync(run))), "status"));
        await Expect.StatusAsync(HttpStatusCode.OK, await ApproveAsync(_agent, proposal));
    }

    [Fact]
    public async Task An_approver_who_lost_the_role_is_refused_at_once()
    {
        var proposal = Assert.Single(Proposals(await RunAsync(Proposal("internal_note", new { body = "Mine." }))));
        // Directly in the database, so the open session still says support agent.
        await Sql.ExecuteAsync(
            $"""
            UPDATE "AspNetUserRoles" SET "RoleId" = (SELECT "Id" FROM "AspNetRoles" WHERE "Name" = 'Requester')
            WHERE "UserId" = '{_colleague.Id}'
            """);

        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "action_not_allowed", await ApproveAsync(_colleague, proposal));
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "action_not_allowed", await RejectAsync(_colleague, proposal));
        Assert.Equal(0, await CountNotesAsync());
    }

    [Fact]
    public async Task A_proposal_that_fails_leaves_nothing_behind()
    {
        // Resolving needs the work to have started, and a comment.
        var run = await RunAsync(
            Proposal("status", new { status = "Resolved", comment = "Fixed." }),
            Proposal("status", new { status = "InProgress" }));
        var proposals = Proposals(run);
        var before = await _agent.TicketAsync(_ticket);

        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "proposal_not_possible", await ApproveAsync(_agent, proposals[0]));
        Assert.Equal(before.GetRawText(), (await _agent.TicketAsync(_ticket)).GetRawText());

        // It waits for the one that has to go first.
        await Expect.StatusAsync(HttpStatusCode.OK, await ApproveAsync(_agent, proposals[1]));
        await Expect.StatusAsync(HttpStatusCode.OK, await ApproveAsync(_agent, proposals[0]));
        Assert.Equal("Fixed.", Text(Assert.Single(await _requester.CommentsAsync(_ticket)), "body"));
    }

    [Fact]
    public async Task Everything_is_saved_together_or_not_at_all()
    {
        var run = await RunAsync(Classify("Hardware", "High"));
        var proposal = Assert.Single(Proposals(run));
        var id = run.GetProperty("id").GetGuid();
        var before = await _agent.TicketAsync(_ticket);
        // The last write of the transaction, the run's version, fails.
        var name = $"fail_{id:N}";
        await Sql.ExecuteAsync(
            $"""
            CREATE FUNCTION {name}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test'; END $$;
            CREATE TRIGGER {name} BEFORE UPDATE ON "AiRuns" FOR EACH ROW WHEN (OLD."Id" = '{id}')
            EXECUTE FUNCTION {name}();
            """);
        try
        {
            Assert.Equal(HttpStatusCode.InternalServerError, (await ApproveAsync(_agent, proposal)).StatusCode);
        }
        finally
        {
            await Sql.ExecuteAsync($"""DROP TRIGGER {name} ON "AiRuns"; DROP FUNCTION {name}();""");
        }

        Assert.Equal(before.GetRawText(), (await _agent.TicketAsync(_ticket)).GetRawText());
        Assert.DoesNotContain(await _agent.HistoryAsync(_ticket), h => h.TryGetProperty("aiRunId", out _));
        Assert.Equal("Pending", Text(Assert.Single(Proposals(await ReadRunAsync(run))), "status"));
        await Expect.StatusAsync(HttpStatusCode.OK, await ApproveAsync(_agent, proposal));
    }

    [Fact]
    public async Task A_rejected_or_expired_proposal_cannot_be_approved()
    {
        var run = await RunAsync(
            Proposal("internal_note", new { body = "No." }), Proposal("internal_note", new { body = "Too late." }));
        var proposals = Proposals(run);

        var rejected = await Expect.StatusAsync(HttpStatusCode.OK, await RejectAsync(_colleague, proposals[0]));
        Assert.Equal(("Rejected", "Cory"), (Text(rejected, "status"), Text(rejected, "decidedByName")));
        await Expect.ProblemAsync(HttpStatusCode.Conflict, "proposal_decided", await ApproveAsync(_agent, proposals[0]));

        Assert.Equal(
            TimeSpan.FromHours(24),
            proposals[1].GetProperty("expiresAt").GetDateTimeOffset() - proposals[1].GetProperty("createdAt").GetDateTimeOffset());
        await Sql.ExecuteAsync(
            $"""
            UPDATE "ActionProposals" SET "CreatedAt" = now() - interval '25 hours', "ExpiresAt" = now() - interval '1 hour'
            WHERE "Id" = '{proposals[1].GetProperty("id").GetGuid()}'
            """);
        Assert.Equal(["Rejected", "Expired"], Proposals(await ReadRunAsync(run)).Select(p => Text(p, "status")));
        await Expect.ProblemAsync(HttpStatusCode.Conflict, "proposal_expired", await ApproveAsync(_agent, proposals[1]));
        Assert.Equal(0, await CountNotesAsync());
    }

    [Fact]
    public async Task An_access_token_or_a_missing_antiforgery_token_decides_nothing()
    {
        var proposal = Assert.Single(Proposals(await RunAsync(Proposal("internal_note", new { body = "No." }))));
        string token;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var run = await AiRunRows.SucceededAsync(_factory, _agent.Id, _ticket);
            token = (await scope.ServiceProvider.GetRequiredService<AccessTokenService>().CreateDelegatedAsync(
                _agent.Id, run, AccessTokenScopes.All.ToArray(), TimeSpan.FromMinutes(5), Token)).Token;
        }

        foreach (var decision in new[] { "approve", "reject" })
        {
            var url = $"/api/ai/proposals/{proposal.GetProperty("id").GetGuid()}/{decision}";
            var withToken = new HttpRequestMessage(HttpMethod.Post, url);
            withToken.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            await Expect.ProblemAsync(
                HttpStatusCode.Forbidden, "access_token_not_accepted",
                await _factory.CreateClient().SendAsync(withToken, Token));
            Assert.Equal(HttpStatusCode.BadRequest, (await _agent.Client.PostAsync(url, null, Token)).StatusCode);
        }

        Assert.Equal(0, await CountNotesAsync());
    }

    [Fact]
    public async Task Proposals_that_are_not_valid_for_the_ticket_are_left_out()
    {
        var other = await _requester.OpenTicketAsync();
        var run = await RunAsync(
            Proposal("internal_note", new { body = "For another ticket." }, ticket: other),
            Proposal("delete", new { }),
            Classify("Made up", "High"),
            Classify("Hardware", "Critical"),
            Classify("Hardware", "4"),
            Proposal("classify", new { category = "Hardware" }),
            Proposal("assign", new { assigneeId = _requester.Id }),
            Proposal("status", new { status = "Open" }),
            Proposal("internal_note", new { body = "Extra.", ticketId = other }),
            Proposal("internal_note", new { body = "Valid." }));

        var kept = Assert.Single(Proposals(run));
        Assert.Equal("""{"body":"Valid."}""", kept.GetProperty("payload").GetRawText());
        Assert.Equal(
            "The API accepted 1 of the 10 proposed actions: the others were not valid for this ticket.",
            Text(run.GetProperty("steps").EnumerateArray().Last(), "summary"));
    }

    [Theory]
    [InlineData("internal_note", "body", " ")]
    [InlineData("internal_note", "body", null)]
    [InlineData("internal_note", "body", 7)]
    [InlineData("escalate", "reason", "")]
    [InlineData("escalate", "reason", "nul\0")]
    [InlineData("assign", "assigneeId", null)]
    [InlineData("assign", "assigneeId", "someone")]
    [InlineData("status", "status", "Done")]
    [InlineData("status", "comment", "Only a comment.")]
    public async Task An_invalid_value_is_left_out(string kind, string field, object? value)
    {
        var run = await RunAsync(Proposal(kind, new Dictionary<string, object?> { [field] = value }));

        Assert.Equal("Succeeded", Text(run, "status"));
        Assert.Empty(Proposals(run));
    }

    [Theory]
    [InlineData("too many")]
    [InlineData("no version")]
    [InlineData("a failed run")]
    [InlineData("a credential")]
    [InlineData("an analysis")]
    public async Task An_answer_whose_proposals_make_no_sense_fails_the_run(string reason)
    {
        var note = Proposal("internal_note", new { body = reason == "a credential" ? ServiceKey : "Text." });
        var run = await RunAsync(
            answer =>
            {
                switch (reason)
                {
                    case "no version":
                        answer.Remove("ticketVersion");
                        break;
                    case "a failed run":
                        (answer["status"], answer["result"], answer["errorCode"]) = ("failed", null, "model_timeout");
                        break;
                    case "an analysis":
                        answer["result"] = StubAiService.Analysis();
                        break;
                }
            },
            [.. Enumerable.Repeat(note, reason == "too many" ? 11 : 1)],
            reason == "an analysis" ? "Analyze" : "Triage");

        Assert.Equal(("Failed", AiRunErrors.InvalidAnswer), (Text(run, "status"), Text(run, "errorCode")));
        Assert.Empty(Proposals(run));
    }

    private static object Proposal(string kind, object payload, Guid? ticket = null) =>
        new { kind, ticketId = ticket, payload, rationale = Why };

    private static object Classify(string category, string priority) =>
        Proposal("classify", new { category, priority });

    private Task<JsonElement> RunAsync(params object[] proposals) => RunAsync(_ => { }, proposals);

    /// <summary>A finished run of Alex on the ticket, which read it as it is now and proposes these actions.</summary>
    private async Task<JsonElement> RunAsync(
        Action<Dictionary<string, object?>> change, object[] proposals, string kind = "Triage")
    {
        var version = await _agent.VersionAsync(_ticket);
        var items = proposals.Select(p =>
        {
            var item = JsonSerializer.SerializeToNode(p)!.AsObject();
            item["ticketId"] ??= _ticket;
            return item;
        }).ToArray();
        _stub.OnRun = (_, _) =>
        {
            var answer = StubAiService.Succeeded();
            answer["result"] = StubAiService.Triage();
            answer["ticketVersion"] = version;
            answer["proposals"] = items;
            change(answer);
            return Task.FromResult(StubAiService.Answer(answer));
        };

        var started = await Expect.StatusAsync(
            HttpStatusCode.Accepted,
            await _agent.SendAsync(HttpMethod.Post, $"/api/tickets/{_ticket}/ai/runs", new { kind }));
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            var run = await ReadRunAsync(started);
            if (Text(run, "status") is "Succeeded" or "Failed")
            {
                return run;
            }

            Assert.True(DateTime.UtcNow < deadline, "The run did not end in 30 s.");
            await Task.Delay(50, Token);
        }
    }

    private async Task<JsonElement> ReadRunAsync(JsonElement run) => await Expect.StatusAsync(
        HttpStatusCode.OK, await _agent.Client.GetAsync($"/api/ai/runs/{run.GetProperty("id").GetGuid()}", Token));

    private static JsonElement[] Proposals(JsonElement run) => [.. run.GetProperty("proposals").EnumerateArray()];

    private static string? Text(JsonElement element, string name) => element.GetProperty(name).GetString();

    private static Task<HttpResponseMessage> ApproveAsync(Person person, JsonElement proposal) =>
        DecideAsync(person, proposal.GetProperty("id").GetGuid(), "approve");

    private static Task<HttpResponseMessage> RejectAsync(Person person, JsonElement proposal) =>
        DecideAsync(person, proposal.GetProperty("id").GetGuid(), "reject");

    private static Task<HttpResponseMessage> DecideAsync(Person person, Guid proposal, string decision) =>
        person.SendAsync(HttpMethod.Post, $"/api/ai/proposals/{proposal}/{decision}", new { });

    private async Task<int> CountNotesAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().TicketInternalNotes
            .CountAsync(n => n.TicketId == _ticket, Token);
    }
}
