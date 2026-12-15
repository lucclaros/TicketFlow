using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

public sealed class TicketAssignmentTests : IAsyncLifetime
{
    private const int Software = 2;
    private const int Network = 3;

    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString);
    private Person _requester = null!;
    private Person _agent = null!;
    private Person _colleague = null!;
    private Person _admin = null!;
    private Guid _ticket;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex");
        _colleague = await Person.SignInAsync(_factory, Roles.SupportAgent, "Cory");
        _admin = await Person.SignInAsync(_factory, Roles.Administrator, "Ada");
        _ticket = await _requester.OpenTicketAsync();
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task An_agent_takes_an_unassigned_ticket_and_the_history_records_it()
    {
        var before = await _agent.TicketAsync(_ticket);

        var after = await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));

        Assert.True(before.GetProperty("actions").GetProperty("take").GetBoolean());
        Assert.False(after.GetProperty("actions").GetProperty("take").GetBoolean());
        Assert.Equal("Alex", after.GetProperty("assigneeName").GetString());
        Assert.Equal("Open", after.GetProperty("status").GetString());
        Assert.NotEqual(before.GetProperty("version").GetUInt32(), after.GetProperty("version").GetUInt32());
        var entry = (await _requester.HistoryAsync(_ticket))[1];
        Assert.Equal(("AssigneeChanged", "Alex", null, "Alex"), Describe(entry));
        // Requesters see who is working on it, not the account id.
        Assert.Equal(JsonValueKind.Null, (await _requester.TicketAsync(_ticket)).GetProperty("assigneeId").ValueKind);
    }

    [Fact]
    public async Task An_agent_cannot_assign_an_unassigned_ticket_to_someone_else_but_an_administrator_can()
    {
        var refused = await _agent.AssignAsync(_ticket, _colleague.Id);
        var allowed = await _admin.AssignAsync(_ticket, _colleague.Id);

        await Expect.ProblemAsync(HttpStatusCode.Forbidden, "action_not_allowed", refused);
        await Expect.StatusAsync(HttpStatusCode.OK, allowed);
        Assert.Equal(2, (await _admin.HistoryAsync(_ticket)).Length);
    }

    [Fact]
    public async Task Only_the_assigned_agent_or_an_administrator_manages_an_assigned_ticket()
    {
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));

        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "action_not_allowed", await _colleague.AssignAsync(_ticket, _colleague.Id));
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "action_not_allowed", await _colleague.AssignAsync(_ticket, null));
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "action_not_allowed", await _colleague.ClassifyAsync(_ticket, Network, "Low"));

        // The assignee hands it over; then the administrator unassigns it.
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _colleague.Id));
        await Expect.StatusAsync(HttpStatusCode.OK, await _admin.AssignAsync(_ticket, null));

        var history = await _admin.HistoryAsync(_ticket);
        Assert.Equal(("AssigneeChanged", "Alex", "Alex", "Cory"), Describe(history[2]));
        Assert.Equal(("AssigneeChanged", "Ada", "Cory", null), Describe(history[3]));
    }

    [Fact]
    public async Task Requesters_cannot_assign_classify_or_list_agents()
    {
        var other = await Person.SignInAsync(_factory, Roles.Requester, "Omar");
        var version = await _requester.VersionAsync(_ticket);

        foreach (var person in new[] { _requester, other })
        {
            var assign = await person.AssignAsync(_ticket, _agent.Id, version);
            var classify = await person.ClassifyAsync(_ticket, Network, "Low", version);
            var agents = await person.Client.GetAsync("/api/agents", Token);

            Assert.Equal(HttpStatusCode.Forbidden, assign.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, classify.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, agents.StatusCode);
        }

        Assert.Single(await _admin.HistoryAsync(_ticket));
    }

    [Fact]
    public async Task Only_support_staff_are_valid_assignees()
    {
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));

        foreach (var target in new[] { _requester.Id, Guid.NewGuid(), _agent.Id })
        {
            var problem = await Expect.StatusAsync(
                HttpStatusCode.BadRequest, await _admin.AssignAsync(_ticket, target));
            Assert.True(problem.GetProperty("errors").TryGetProperty("AssigneeId", out _));
        }

        var agents = await _agent.Client.GetFromJsonAsync<JsonElement>("/api/agents", Token);
        var ids = agents.EnumerateArray().Select(a => a.GetProperty("id").GetGuid()).ToArray();
        Assert.Contains(_admin.Id, ids);
        Assert.DoesNotContain(_requester.Id, ids);
        Assert.Equal(2, (await _admin.HistoryAsync(_ticket)).Length);
    }

    [Fact]
    public async Task The_assignee_and_version_must_be_stated()
    {
        var version = await _admin.VersionAsync(_ticket);
        var url = $"/api/tickets/{_ticket}/assignee";

        var noAssignee = await _admin.SendAsync(HttpMethod.Put, url, new { version });
        var noVersion = await _admin.SendAsync(HttpMethod.Put, url, new { assigneeId = _agent.Id });
        var noToken = await _admin.Client.PutAsJsonAsync(url, new { assigneeId = _agent.Id, version }, Token);

        Assert.Equal(HttpStatusCode.BadRequest, noAssignee.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noVersion.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        Assert.Single(await _admin.HistoryAsync(_ticket));
    }

    [Fact]
    public async Task A_ticket_can_be_left_unassigned_only_while_open()
    {
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));
        await SetStatusAsync(TicketStatus.InProgress);

        await Expect.ProblemAsync(HttpStatusCode.Conflict, "invalid_state", await _admin.AssignAsync(_ticket, null));
        var reassigned = await Expect.StatusAsync(
            HttpStatusCode.OK, await _admin.AssignAsync(_ticket, _colleague.Id));

        Assert.Equal("InProgress", reassigned.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(TicketStatus.Resolved, HttpStatusCode.OK)]
    [InlineData(TicketStatus.Closed, HttpStatusCode.Conflict)]
    public async Task Finished_tickets_cannot_be_reassigned_and_closed_ones_cannot_be_classified(
        TicketStatus status, HttpStatusCode classification)
    {
        await SetStatusAsync(status);

        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "invalid_state", await _admin.AssignAsync(_ticket, _agent.Id));
        var response = await _admin.ClassifyAsync(_ticket, Network, "High");

        Assert.Equal(classification, response.StatusCode);
    }

    [Fact]
    public async Task Classification_records_each_value_that_changed()
    {
        var both = await Expect.StatusAsync(
            HttpStatusCode.OK, await _agent.ClassifyAsync(_ticket, Network, "Urgent"));
        var unchanged = await Expect.StatusAsync(
            HttpStatusCode.OK, await _agent.ClassifyAsync(_ticket, Network, "Urgent"));

        Assert.Equal("Network", both.GetProperty("category").GetProperty("name").GetString());
        Assert.Equal(both.GetProperty("version").GetUInt32(), unchanged.GetProperty("version").GetUInt32());
        var history = await _agent.HistoryAsync(_ticket);
        Assert.Equal(3, history.Length);
        Assert.Equal(("CategoryChanged", "Alex", "Software", "Network"), Describe(history[1]));
        Assert.Equal(("PriorityChanged", "Alex", "Medium", "Urgent"), Describe(history[2]));
    }

    [Theory]
    [InlineData(999999, "Low")]
    [InlineData(Software, "Critical")]
    public async Task Invalid_classification_is_rejected(int categoryId, string priority)
    {
        var response = await _agent.ClassifyAsync(_ticket, categoryId, priority);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Single(await _agent.HistoryAsync(_ticket));
    }

    [Fact]
    public async Task A_stale_version_is_rejected_without_changing_anything()
    {
        var read = await _agent.VersionAsync(_ticket);
        await Expect.StatusAsync(HttpStatusCode.OK, await _colleague.ClassifyAsync(_ticket, Network, "Low"));

        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "version_conflict", await _agent.AssignAsync(_ticket, _agent.Id, read));
        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "version_conflict", await _agent.ClassifyAsync(_ticket, Software, "High", read));

        Assert.Equal(3, (await _agent.HistoryAsync(_ticket)).Length);
        Assert.Equal(JsonValueKind.Null, (await _agent.TicketAsync(_ticket)).GetProperty("assigneeName").ValueKind);
    }

    [Fact]
    public async Task Two_agents_taking_a_ticket_at_once_produce_one_winner_and_one_event()
    {
        var version = await _agent.VersionAsync(_ticket);

        var responses = await Race.OnTicketAsync(
            _ticket,
            () => _agent.AssignAsync(_ticket, _agent.Id, version),
            () => _colleague.AssignAsync(_ticket, _colleague.Id, version));

        var winner = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        var loser = Assert.Single(responses, r => r != winner);
        await Expect.ProblemAsync(HttpStatusCode.Conflict, "version_conflict", loser);
        var history = await _admin.HistoryAsync(_ticket);
        Assert.Equal(2, history.Length);
        Assert.Equal(
            (await Expect.StatusAsync(HttpStatusCode.OK, winner)).GetProperty("assigneeName").GetString(),
            history[1].GetProperty("newValue").GetString());
    }

    [Fact]
    public async Task Actions_on_a_ticket_that_does_not_exist_are_not_found()
    {
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ticket_not_found", await _admin.AssignAsync(Guid.NewGuid(), _agent.Id, 1));
    }

    private Task SetStatusAsync(TicketStatus status) => Sql.ExecuteAsync(
        $"""
        UPDATE "Tickets" SET "Status" = {(short)status},
          "ResolvedAt" = CASE WHEN {(short)status} = 4 THEN "CreatedAt" END
        WHERE "Id" = '{_ticket}'
        """);

    private static (string?, string?, string?, string?) Describe(JsonElement entry) => (
        entry.GetProperty("eventType").GetString(),
        entry.GetProperty("actorName").GetString(),
        entry.GetProperty("oldValue").GetString(),
        entry.GetProperty("newValue").GetString());
}
