using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

public sealed class TicketCommentTests : IAsyncLifetime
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
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Participants_write_and_everyone_who_sees_the_ticket_reads()
    {
        var before = await _requester.VersionAsync(_ticket);

        var created = await Expect.StatusAsync(
            HttpStatusCode.Created, await _requester.CommentAsync(_ticket, "  Any news?  "));
        await Expect.StatusAsync(HttpStatusCode.Created, await _agent.CommentAsync(_ticket, "Looking."));
        await Expect.StatusAsync(HttpStatusCode.Created, await _admin.CommentAsync(_ticket, "Noted."));

        Assert.Equal("Any news?", created.GetProperty("comment").GetProperty("body").GetString());
        Assert.NotEqual(before, created.GetProperty("ticket").GetProperty("version").GetUInt32());
        foreach (var reader in new[] { _requester, _agent, _colleague, _admin })
        {
            var comments = await reader.CommentsAsync(_ticket);
            Assert.Equal(
                [("Rita", true, "Any news?"), ("Alex", false, "Looking."), ("Ada", false, "Noted.")],
                comments.Select(c => (
                    c.GetProperty("authorName").GetString()!,
                    c.GetProperty("byRequester").GetBoolean(),
                    c.GetProperty("body").GetString()!)));
            Assert.Equal(
                "id authorName byRequester body createdAt",
                string.Join(' ', comments[0].EnumerateObject().Select(p => p.Name)));
        }

        // Another agent reads but does not write.
        var view = await _colleague.TicketAsync(_ticket);
        Assert.False(view.GetProperty("actions").GetProperty("comment").GetBoolean());
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "action_not_allowed", await _colleague.CommentAsync(_ticket, "Me too."));
        Assert.Equal(3, (await _admin.CommentsAsync(_ticket)).Length);
    }

    [Fact]
    public async Task The_server_decides_the_author_and_date()
    {
        var response = await _requester.SendAsync(
            HttpMethod.Post,
            $"/api/tickets/{_ticket}/comments",
            new
            {
                body = "Mine",
                version = await _requester.VersionAsync(_ticket),
                authorId = _admin.Id,
                createdAt = "1999-01-01T00:00:00Z",
            });

        var comment = (await Expect.StatusAsync(HttpStatusCode.Created, response)).GetProperty("comment");
        Assert.Equal("Rita", comment.GetProperty("authorName").GetString());
        Assert.True(comment.GetProperty("createdAt").GetDateTimeOffset().Year > 2000);
    }

    [Fact]
    public async Task Another_requester_cannot_tell_the_ticket_exists()
    {
        var stranger = await Person.SignInAsync(_factory, Roles.Requester, "Omar");

        foreach (var id in new[] { _ticket, Guid.NewGuid() })
        {
            await Expect.ProblemAsync(
                HttpStatusCode.NotFound, "ticket_not_found",
                await stranger.Client.GetAsync($"/api/tickets/{id}/comments", Token));
            await Expect.ProblemAsync(
                HttpStatusCode.NotFound, "ticket_not_found", await stranger.CommentAsync(id, "Hello", version: 1));
        }

        using var anonymous = _factory.CreateClient();
        var response = await anonymous.GetAsync($"/api/tickets/{_ticket}/comments", Token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    [InlineData("nul\0")]
    [InlineData(null)]
    public async Task Invalid_text_or_a_missing_token_saves_nothing(string? body)
    {
        var url = $"/api/tickets/{_ticket}/comments";
        var version = await _requester.VersionAsync(_ticket);

        var invalid = await _requester.SendAsync(HttpMethod.Post, url, new { body, version });
        var tooLong = await _requester.CommentAsync(_ticket, new string('a', TicketComment.BodyMaxLength + 1));
        var noVersion = await _requester.SendAsync(HttpMethod.Post, url, new { body = "Text" });
        var noToken = await _requester.Client.PostAsJsonAsync(url, new { body = "Text", version }, Token);

        foreach (var response in new[] { invalid, tooLong, noVersion, noToken })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Empty(await _requester.CommentsAsync(_ticket));
    }

    [Fact]
    public async Task The_requesters_answer_puts_a_waiting_ticket_back_in_progress()
    {
        await AskTheRequesterAsync();

        // The assignee's own comment does not end the wait.
        await Expect.StatusAsync(HttpStatusCode.Created, await _agent.CommentAsync(_ticket, "Which model?"));
        Assert.Equal("WaitingForRequester", await StatusAsync());
        var answered = await Expect.StatusAsync(
            HttpStatusCode.Created, await _requester.CommentAsync(_ticket, "The blue one."));

        Assert.Equal("InProgress", answered.GetProperty("ticket").GetProperty("status").GetString());
        var entry = (await _agent.HistoryAsync(_ticket))[^1];
        Assert.Equal("StatusChanged", entry.GetProperty("eventType").GetString());
        Assert.Equal("WaitingForRequester", entry.GetProperty("oldValue").GetString());
        Assert.Equal("InProgress", entry.GetProperty("newValue").GetString());
        Assert.Equal(
            answered.GetProperty("comment").GetProperty("id").GetGuid(), entry.GetProperty("commentId").GetGuid());
    }

    [Fact]
    public async Task Nothing_of_an_answer_is_saved_when_the_reactivation_cannot_be_recorded()
    {
        await AskTheRequesterAsync();
        var version = await _requester.VersionAsync(_ticket);
        var name = $"fail_history_{_ticket:N}";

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
            var response = await _requester.CommentAsync(_ticket, "Here it is.");

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Empty(await _requester.CommentsAsync(_ticket));
            Assert.Equal("WaitingForRequester", await StatusAsync());
            Assert.Equal(version, await _requester.VersionAsync(_ticket));
        }
        finally
        {
            await Sql.ExecuteAsync($"""DROP TRIGGER {name} ON "TicketHistory"; DROP FUNCTION {name}();""");
        }
    }

    [Fact]
    public async Task A_comment_on_a_resolved_ticket_does_not_reopen_it()
    {
        await ResolveAsync();

        var response = await Expect.StatusAsync(
            HttpStatusCode.Created, await _requester.CommentAsync(_ticket, "Thanks!"));

        Assert.Equal("Resolved", response.GetProperty("ticket").GetProperty("status").GetString());
        Assert.NotNull((await StoredAsync()).ResolvedAt);
    }

    [Fact]
    public async Task A_closed_ticket_keeps_its_conversation_and_takes_nothing_new()
    {
        await Expect.StatusAsync(HttpStatusCode.Created, await _requester.CommentAsync(_ticket, "First."));
        await ResolveAsync();
        await Expect.StatusAsync(HttpStatusCode.OK, await _requester.StatusAsync(_ticket, TicketStatus.Closed));

        foreach (var person in new[] { _requester, _agent, _admin })
        {
            await Expect.ProblemAsync(
                HttpStatusCode.Conflict, "invalid_state", await person.CommentAsync(_ticket, "Late."));
            Assert.Equal(["First.", "Fixed."], (await person.CommentsAsync(_ticket)).Select(Body));
        }
    }

    [Fact]
    public async Task Every_comment_changes_the_version_even_when_the_time_does_not_advance()
    {
        // A clock stopped in the past: UpdatedAt cannot move after the ticket is opened.
        var clock = new StoppedClock(new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, clock: clock);
        var requester = await Person.SignInAsync(factory, Roles.Requester, "Rita");
        var admin = await Person.SignInAsync(factory, Roles.Administrator, "Ada");
        var ticket = await requester.OpenTicketAsync();
        var read = await requester.VersionAsync(ticket);
        var updatedAt = (await requester.TicketAsync(ticket)).GetProperty("updatedAt").GetString();

        var first = await Expect.StatusAsync(
            HttpStatusCode.Created, await requester.CommentAsync(ticket, "One", read));
        var stale = await admin.CommentAsync(ticket, "Two", read);

        var after = first.GetProperty("ticket");
        Assert.Equal(updatedAt, after.GetProperty("updatedAt").GetString());
        Assert.NotEqual(read, after.GetProperty("version").GetUInt32());
        await Expect.ProblemAsync(HttpStatusCode.Conflict, "version_conflict", stale);

        // The same when both collide while saving.
        var version = await requester.VersionAsync(ticket);
        var responses = await Race.OnTicketAsync(
            ticket,
            () => requester.CommentAsync(ticket, "Three", version),
            () => admin.CommentAsync(ticket, "Four", version));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(2, (await admin.CommentsAsync(ticket)).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_comment_racing_a_close_leaves_no_partial_result(bool commentFirst)
    {
        await ResolveAsync();
        var version = await _requester.VersionAsync(_ticket);
        Task<HttpResponseMessage> Comment() => _agent.CommentAsync(_ticket, "One more thing.", version);
        Task<HttpResponseMessage> Close() => _requester.StatusAsync(_ticket, TicketStatus.Closed, null, version);

        var responses = await Race.OnTicketAsync(
            _ticket, commentFirst ? Comment : Close, commentFirst ? Close : Comment);

        var winner = Assert.Single(responses, r => r.IsSuccessStatusCode);
        await Expect.ProblemAsync(
            HttpStatusCode.Conflict, "version_conflict", Assert.Single(responses, r => r != winner));
        var closed = winner.StatusCode == HttpStatusCode.OK;
        Assert.Equal(closed ? "Closed" : "Resolved", await StatusAsync());
        Assert.Equal(
            closed ? ["Fixed."] : ["Fixed.", "One more thing."],
            (await _agent.CommentsAsync(_ticket)).Select(Body));
    }

    private static string Body(JsonElement comment) => comment.GetProperty("body").GetString()!;

    private async Task<string> StatusAsync() =>
        (await _requester.TicketAsync(_ticket)).GetProperty("status").GetString()!;

    private async Task<Ticket> StoredAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await database.Tickets.AsNoTracking().SingleAsync(t => t.Id == _ticket, Token);
    }

    private async Task AskTheRequesterAsync()
    {
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.InProgress));
        await Expect.StatusAsync(
            HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.WaitingForRequester));
    }

    private async Task ResolveAsync()
    {
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.InProgress));
        await Expect.StatusAsync(
            HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.Resolved, "Fixed."));
    }

    private sealed class StoppedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
