using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

public sealed class InternalNoteTests : IAsyncLifetime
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
    public async Task Any_support_staff_writes_and_reads_them()
    {
        var created = await Expect.StatusAsync(HttpStatusCode.Created, await NoteAsync(_agent, "  Known fault.  "));
        // Unlike a comment, a colleague who does not have the ticket can write too.
        await Expect.StatusAsync(HttpStatusCode.Created, await NoteAsync(_colleague, "Seen it before."));
        await Expect.StatusAsync(HttpStatusCode.Created, await NoteAsync(_admin, "Vendor called."));

        Assert.Equal("Known fault.", created.GetProperty("body").GetString());
        Assert.Equal(
            "id authorName body createdAt", string.Join(' ', created.EnumerateObject().Select(p => p.Name)));
        foreach (var reader in new[] { _agent, _colleague, _admin })
        {
            Assert.Equal(
                [("Alex", "Known fault."), ("Cory", "Seen it before."), ("Ada", "Vendor called.")],
                (await NotesAsync(reader)).Select(n => (
                    n.GetProperty("authorName").GetString()!, n.GetProperty("body").GetString()!)));
        }
    }

    [Fact]
    public async Task A_requester_sees_no_trace_of_a_note()
    {
        var word = $"secret{Guid.NewGuid():N}";
        string[] urls =
        [
            $"/api/tickets/{_ticket}",
            $"/api/tickets/{_ticket}/comments",
            $"/api/tickets/{_ticket}/history",
            "/api/tickets?page=1",
            "/api/dashboard/summary",
        ];
        var before = await ReadAsync(_requester, urls);
        var staffBefore = await ReadAsync(_agent, urls[..3]);

        await Expect.StatusAsync(HttpStatusCode.Created, await NoteAsync(_agent, $"The {word} is out."));

        // The same bytes: the version and the date of the last change are in them.
        Assert.Equal(before, await ReadAsync(_requester, urls));
        Assert.Equal(staffBefore, await ReadAsync(_agent, urls[..3]));
        Assert.Contains("\"version\"", before[0]);
        Assert.Contains("\"updatedAt\"", before[3]);
        foreach (var person in new[] { _requester, _agent })
        {
            var search = await person.Client.GetFromJsonAsync<JsonElement>($"/api/tickets?page=1&search={word}", Token);
            Assert.Equal(0, search.GetProperty("totalCount").GetInt32());
        }

        // It is in its own table only.
        Assert.Equal(1, await Rows.ContainingAsync(word));
    }

    [Fact]
    public async Task Requesters_and_strangers_are_refused()
    {
        var url = Url(_ticket);
        foreach (var id in new[] { _ticket, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await _requester.Client.GetAsync(Url(id), Token)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await _requester.SendAsync(HttpMethod.Post, Url(id), new { body = "Mine" })).StatusCode);
        }

        using var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, Token)).StatusCode);

        var unknown = Url(Guid.NewGuid());
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ticket_not_found", await _agent.Client.GetAsync(unknown, Token));
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ticket_not_found",
            await _agent.SendAsync(HttpMethod.Post, unknown, new { body = "Lost" }));
        Assert.Empty(await NotesAsync(_agent));
    }

    [Fact]
    public async Task A_note_does_not_get_in_the_way_of_a_change()
    {
        var version = await _agent.VersionAsync(_ticket);
        await Expect.StatusAsync(HttpStatusCode.Created, await NoteAsync(_colleague, "While you write."));

        // The version that was read before the note is still good.
        await Expect.StatusAsync(HttpStatusCode.Created, await _requester.CommentAsync(_ticket, "Hello?", version));
    }

    [Fact]
    public async Task A_closed_ticket_still_takes_notes()
    {
        await Expect.StatusAsync(
            HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.InProgress));
        await Expect.StatusAsync(
            HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.Resolved, "Fixed."));
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.StatusAsync(_ticket, TicketStatus.Closed));

        await Expect.StatusAsync(HttpStatusCode.Created, await NoteAsync(_agent, "It was the cable."));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \n ")]
    [InlineData("nul\0")]
    [InlineData(null)]
    public async Task Invalid_text_or_a_missing_token_saves_nothing(string? body)
    {
        var invalid = await _agent.SendAsync(HttpMethod.Post, Url(_ticket), new { body });
        var tooLong = await NoteAsync(_agent, new string('a', TicketInternalNote.BodyMaxLength + 1));
        var noToken = await _agent.Client.PostAsJsonAsync(Url(_ticket), new { body = "Text" }, Token);

        foreach (var response in new[] { invalid, tooLong, noToken })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Empty(await NotesAsync(_agent));
    }

    [Fact]
    public async Task The_server_decides_the_author_and_date()
    {
        var note = await Expect.StatusAsync(
            HttpStatusCode.Created,
            await _agent.SendAsync(
                HttpMethod.Post,
                Url(_ticket),
                new { body = "Mine", authorId = _admin.Id, createdAt = "1999-01-01T00:00:00Z" }));

        Assert.Equal("Alex", note.GetProperty("authorName").GetString());
        Assert.True(note.GetProperty("createdAt").GetDateTimeOffset().Year > 2000);
    }

    private static string Url(Guid ticket) => $"/api/tickets/{ticket}/internal-notes";

    private Task<HttpResponseMessage> NoteAsync(Person author, string body) =>
        author.SendAsync(HttpMethod.Post, Url(_ticket), new { body });

    private async Task<JsonElement[]> NotesAsync(Person reader) =>
        [.. (await reader.Client.GetFromJsonAsync<JsonElement>(Url(_ticket), Token)).EnumerateArray()];

    private static async Task<string[]> ReadAsync(Person person, string[] urls)
    {
        var bodies = new List<string>();
        foreach (var url in urls)
        {
            var response = await person.Client.GetAsync(url, Token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync(Token));
        }

        return [.. bodies];
    }
}
