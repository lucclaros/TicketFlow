using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

public sealed class TicketStatusTests : IAsyncLifetime
{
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
    public async Task Resolving_saves_status_date_comment_and_history_together()
    {
        await StartWorkAsync();

        var resolved = await Expect.StatusAsync(
            HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.Resolved, "  Reset the password.  "));

        Assert.Equal("Resolved", resolved.GetProperty("status").GetString());
        var stored = await StoredAsync();
        Assert.NotNull(stored.Ticket.ResolvedAt);
        var comment = Assert.Single(stored.Comments);
        Assert.Equal(("Reset the password.", _agent.Id), (comment.Body, comment.AuthorId));
        var entry = (await _requester.HistoryAsync(_ticket))[^1];
        Assert.Equal("StatusChanged", entry.GetProperty("eventType").GetString());
        Assert.Equal("InProgress", entry.GetProperty("oldValue").GetString());
        Assert.Equal("Resolved", entry.GetProperty("newValue").GetString());
        Assert.Equal("Reset the password.", entry.GetProperty("comment").GetString());
    }

    [Fact]
    public async Task Nothing_of_a_resolution_is_saved_when_the_history_cannot_be_written()
    {
        await StartWorkAsync();
        var before = await StoredAsync();
        var name = $"fail_history_{_ticket:N}";

        // Only fails entries of this ticket, so other tests are unaffected.
        await Sql.ExecuteAsync(
            $"""
            CREATE FUNCTION {name}() RETURNS trigger AS $$
            BEGIN
              IF NEW."TicketId" = '{_ticket}' THEN RAISE EXCEPTION 'forced history failure'; END IF;
              RETURN NEW;
            END $$ LANGUAGE plpgsql;
            CREATE TRIGGER {name} BEFORE INSERT ON "TicketHistory" FOR EACH ROW EXECUTE FUNCTION {name}();
            """);

        try
        {
            var response = await _agent.StatusAsync(_ticket, TicketStatus.Resolved, "Fixed.");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            var after = await StoredAsync();
            Assert.Equal(TicketStatus.InProgress, after.Ticket.Status);
            Assert.Null(after.Ticket.ResolvedAt);
            Assert.Equal(before.Ticket.Version, after.Ticket.Version);
            Assert.Empty(after.Comments);
        }
        finally
        {
            await Sql.ExecuteAsync($"""DROP TRIGGER {name} ON "TicketHistory"; DROP FUNCTION {name}();""");
        }
    }

    [Fact]
    public async Task The_requester_reopens_with_a_reason_and_then_closes()
    {
        await ResolveAsync();

        await Expect.StatusAsync(
            HttpStatusCode.BadRequest, await _requester.StatusAsync(_ticket, TicketStatus.InProgress));
        var reopened = await Expect.StatusAsync(
            HttpStatusCode.OK,
            await _requester.StatusAsync(_ticket, TicketStatus.InProgress, "It happens again."));
        var stored = await StoredAsync();
        await ResolveAgainAsync();
        var closed = await Expect.StatusAsync(
            HttpStatusCode.OK, await _requester.StatusAsync(_ticket, TicketStatus.Closed));

        Assert.Equal("InProgress", reopened.GetProperty("status").GetString());
        Assert.Equal("Alex", reopened.GetProperty("assigneeName").GetString());
        Assert.Null(stored.Ticket.ResolvedAt);
        Assert.Contains(stored.Comments, c => c.Body == "It happens again." && c.AuthorId == _requester.Id);
        Assert.Equal("Closed", closed.GetProperty("status").GetString());
        Assert.Empty(closed.GetProperty("actions").GetProperty("transitions").EnumerateArray());
    }

    [Fact]
    public async Task Reopening_opens_the_ticket_unassigned_when_the_assignee_lost_the_role()
    {
        await ResolveAsync();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var agent = (await users.FindByIdAsync(_agent.Id.ToString()))!;
            Assert.True((await users.RemoveFromRoleAsync(agent, Roles.SupportAgent)).Succeeded);
            Assert.True((await users.AddToRoleAsync(agent, Roles.Requester)).Succeeded);
        }

        var reopened = await Expect.StatusAsync(
            HttpStatusCode.OK, await _requester.StatusAsync(_ticket, TicketStatus.InProgress, "Again."));

        Assert.Equal("Open", reopened.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, reopened.GetProperty("assigneeName").ValueKind);
        var history = await _admin.HistoryAsync(_ticket);
        Assert.Equal(("StatusChanged", "Resolved", "Open"), Describe(history[^2]));
        Assert.Equal(("AssigneeChanged", "Alex", null), Describe(history[^1]));
    }

    [Fact]
    public async Task Only_the_assigned_agent_or_an_administrator_moves_the_ticket()
    {
        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "assignee_required",
            await _admin.StatusAsync(_ticket, TicketStatus.InProgress));
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));

        foreach (var person in new[] { _colleague, _requester })
        {
            await Expect.ProblemAsync(
                HttpStatusCode.Forbidden, "action_not_allowed",
                await person.StatusAsync(_ticket, TicketStatus.InProgress));
        }

        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.InProgress));
        Assert.Equal(3, (await _admin.HistoryAsync(_ticket)).Length);
    }

    [Fact]
    public async Task Only_an_administrator_closes_an_open_ticket_and_closed_is_final()
    {
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "action_not_allowed",
            await _agent.StatusAsync(_ticket, TicketStatus.Closed, "Duplicate."));
        Assert.Equal(
            HttpStatusCode.BadRequest, (await _admin.StatusAsync(_ticket, TicketStatus.Closed)).StatusCode);
        await Expect.StatusAsync(
            HttpStatusCode.OK, await _admin.StatusAsync(_ticket, TicketStatus.Closed, "Duplicate."));

        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "invalid_state",
            await _admin.StatusAsync(_ticket, TicketStatus.InProgress, "Reopen."));
        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "invalid_state", await _admin.AssignAsync(_ticket, _agent.Id));
        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "invalid_state", await _admin.ClassifyAsync(_ticket, 3, "Low"));
        Assert.Equal(HttpStatusCode.OK, (await _requester.Client.GetAsync($"/api/tickets/{_ticket}", Token)).StatusCode);
        Assert.Equal(2, (await _requester.HistoryAsync(_ticket)).Length);
    }

    [Fact]
    public async Task Another_requester_cannot_tell_the_ticket_exists()
    {
        var stranger = await Person.SignInAsync(_factory, Roles.Requester, "Omar");

        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ticket_not_found",
            await stranger.StatusAsync(_ticket, TicketStatus.Closed, null, version: 1));
    }

    [Fact]
    public async Task A_stale_version_leaves_no_comment()
    {
        await StartWorkAsync();
        var read = await _agent.VersionAsync(_ticket);
        await Expect.StatusAsync(HttpStatusCode.OK, await _admin.ClassifyAsync(_ticket, 3, "High"));

        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "version_conflict",
            await _agent.StatusAsync(_ticket, TicketStatus.Resolved, "Fixed.", read));

        Assert.Empty((await StoredAsync()).Comments);
    }

    [Fact]
    public async Task Of_two_resolutions_at_once_only_one_is_saved()
    {
        await StartWorkAsync();
        var version = await _agent.VersionAsync(_ticket);

        var responses = await Race.OnTicketAsync(
            _ticket,
            () => _agent.StatusAsync(_ticket, TicketStatus.Resolved, "Agent fixed it.", version),
            () => _admin.StatusAsync(_ticket, TicketStatus.Resolved, "Administrator fixed it.", version));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "version_conflict",
            Assert.Single(responses, r => r.StatusCode != HttpStatusCode.OK));
        Assert.Single((await StoredAsync()).Comments);
        Assert.Equal(4, (await _admin.HistoryAsync(_ticket)).Length);
    }

    private async Task StartWorkAsync()
    {
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.InProgress));
    }

    private async Task ResolveAsync()
    {
        await StartWorkAsync();
        await ResolveAgainAsync();
    }

    private async Task ResolveAgainAsync() => await Expect.StatusAsync(
        HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.Resolved, "Fixed."));

    private async Task<(Ticket Ticket, TicketComment[] Comments)> StoredAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (
            await database.Tickets.AsNoTracking().SingleAsync(t => t.Id == _ticket, Token),
            await database.TicketComments.Where(c => c.TicketId == _ticket).ToArrayAsync(Token));
    }

    private static (string?, string?, string?) Describe(JsonElement entry) => (
        entry.GetProperty("eventType").GetString(),
        entry.GetProperty("oldValue").GetString(),
        entry.GetProperty("newValue").GetString());
}
