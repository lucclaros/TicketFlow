using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// Publishing a resolved ticket to the knowledge base (AD-06, P4.4, T-029). Each ticket's text holds this instance's
/// tag, and the documents are deleted afterwards, as <see cref="KnowledgeBaseApiTests"/> does.
/// </summary>
[Collection(nameof(KnowledgeBaseApiTests))]
public sealed class TicketArticleTests : IAsyncLifetime
{
    private readonly CapturedLogs _logs = new();
    private readonly string _tag = $"arttest-{Guid.NewGuid():N}"[..20];
    private readonly List<Guid> _tickets = [];
    private ApiFactory _factory = null!;
    private Person _requester = null!;
    private Person _agent = null!;
    private Person _colleague = null!;
    private Person _admin = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _factory = new ApiFactory(TestDatabase.ConnectionString, logs: _logs);
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita Gómez");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alexis Vega");
        _colleague = await Person.SignInAsync(_factory, Roles.SupportAgent, "Corina Paz");
        _admin = await Person.SignInAsync(_factory, Roles.Administrator, "Adela Ruiz");
    }

    public async ValueTask DisposeAsync()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().KbDocuments
                .Where(d => _tickets.Contains(d.SourceTicketId!.Value) || d.Title.Contains(_tag))
                .ExecuteDeleteAsync(CancellationToken.None);
        }

        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task A_draft_has_the_problem_and_the_resolution_without_personal_data()
    {
        var ticket = await OpenAsync(
            "Rita cannot reach the VPN",
            "I am Rita Gomez, rita@example.com, +54 11 4555-1234. My password is Verano2024. Server 10.1.2.3.");
        // Whoever had it before is on the ticket too.
        await Expect.StatusAsync(HttpStatusCode.OK, await _admin.AssignAsync(ticket, _colleague.Id));
        await Expect.StatusAsync(HttpStatusCode.OK, await _admin.AssignAsync(ticket, _agent.Id));
        await Expect.StatusAsync(
            HttpStatusCode.Created,
            await _agent.SendAsync(HttpMethod.Post, $"/api/tickets/{ticket}/internal-notes", new { body = "Secretnote of ours." }));
        await Expect.StatusAsync(HttpStatusCode.Created, await _agent.CommentAsync(ticket, "Only a chatty comment."));
        await StatusAsync(_agent, ticket, TicketStatus.InProgress);
        await StatusAsync(_agent, ticket, TicketStatus.Resolved, "First try.");
        await StatusAsync(_requester, ticket, TicketStatus.InProgress, "Still broken.");
        await StatusAsync(_agent, ticket, TicketStatus.Resolved, "Corina renewed the lease.\r\nThanks, Alexis");

        var draft = await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(_agent, ticket, "/draft"));

        Assert.Equal("[requester] cannot reach the VPN", draft.GetProperty("title").GetString());
        Assert.Equal(
            """
            ## Problem

            I am [requester], [email], [phone number]. My password is [password]. Server [IP address].

            ## Resolution

            [agent] renewed the lease.
            Thanks, [agent]

            """.ReplaceLineEndings("\n"),
            draft.GetProperty("body").GetString());
        Assert.Equal(
            ["Name 4", "Email 1", "Phone 1", "IpAddress 1", "Password 1"],
            draft.GetProperty("replaced").EnumerateArray()
                .Select(r => $"{r.GetProperty("kind").GetString()} {r.GetProperty("count").GetInt32()}"));
        // Preparing it stores nothing, and what was found is in no log.
        Assert.Equal(0, await DocumentsAsync(ticket));
        Assert.Empty(LoggedWith("Verano2024"));
    }

    [Fact]
    public async Task What_a_person_publishes_is_for_staff_and_linked_to_the_ticket()
    {
        var ticket = await ResolvedAsync();
        var number = (await _agent.TicketAsync(ticket)).GetProperty("number").GetInt32();
        Assert.True((await ArticleAsync(_agent, ticket)).GetProperty("canPublish").GetBoolean());

        // Nobody can choose another audience or another ticket: the request has no place for them.
        var created = await Expect.StatusAsync(HttpStatusCode.Created, await _agent.SendAsync(
            HttpMethod.Post,
            Url(ticket),
            new { title = $"  VPN {_tag} ", body = "Renew the\r\nlease.", audience = "Everyone", sourceTicketId = Guid.NewGuid() }));

        var id = created.GetProperty("document").GetProperty("id").GetGuid();
        Assert.False(created.GetProperty("canPublish").GetBoolean());
        var document = (await Expect.StatusAsync(
            HttpStatusCode.OK, await _colleague.Client.GetAsync($"/api/kb/documents/{id}", Token))).GetProperty("document");
        Assert.Equal($"VPN {_tag}", document.GetProperty("title").GetString());
        Assert.Equal("Staff", document.GetProperty("audience").GetString());
        Assert.Equal("Pending", document.GetProperty("status").GetString());
        Assert.Equal("Queued", document.GetProperty("latestJob").GetProperty("status").GetString());
        Assert.Equal($"ticket-{number}.md", document.GetProperty("fileName").GetString());
        Assert.Equal(
            (ticket, number),
            (document.GetProperty("sourceTicket").GetProperty("id").GetGuid(), document.GetProperty("sourceTicket").GetProperty("number").GetInt32()));
        Assert.Equal($"# VPN {_tag}\n\nRenew the\nlease.\n", await FileAsync(id));

        // Any staff see it from the ticket. The requester sees nothing, and neither the ticket nor its history changed.
        var seen = await ArticleAsync(_colleague, ticket);
        Assert.False(seen.GetProperty("canPublish").GetBoolean());
        Assert.Equal(id, seen.GetProperty("document").GetProperty("id").GetGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(_requester, ticket)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden, (await _requester.Client.GetAsync($"/api/kb/documents/{id}", Token)).StatusCode);
        foreach (var url in new[] { "", "/history", "/comments" })
        {
            var text = await _requester.Client.GetStringAsync($"/api/tickets/{ticket}{url}", Token);
            Assert.DoesNotContain(id.ToString(), text, StringComparison.Ordinal);
            Assert.DoesNotContain(_tag + " ", text, StringComparison.Ordinal);
        }

        // Not even in the database can it become readable by everyone.
        var refused = await Assert.ThrowsAsync<PostgresException>(() => Sql.ExecuteAsync(
            $"""UPDATE ai."KbDocuments" SET "Audience" = 'Everyone' WHERE "Id" = '{id}'"""));
        Assert.Equal("CK_KbDocuments_SourceTicketId", refused.ConstraintName);
    }

    [Fact]
    public async Task The_server_checks_the_text_again_and_refuses_what_is_left()
    {
        var ticket = await ResolvedAsync();

        var refused = await Expect.StatusAsync(
            HttpStatusCode.BadRequest,
            await PublishAsync(_agent, ticket, "Ask Rita", "Write to it@example.com or it@example.com, password: Hidden77"));

        Assert.Equal("kb_article_not_redacted", refused.GetProperty("code").GetString());
        Assert.Equal(
            ["Name Rita", "Password Hidden77", "Email it@example.com"],
            refused.GetProperty("findings").EnumerateArray()
                .Select(f => $"{f.GetProperty("kind").GetString()} {f.GetProperty("text").GetString()}"));
        Assert.Equal(0, await DocumentsAsync(ticket));
        Assert.Empty(LoggedWith("Hidden77"));

        // The draft itself goes through as it is.
        var draft = await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(_agent, ticket, "/draft"));
        await Expect.StatusAsync(HttpStatusCode.Created, await PublishAsync(
            _agent, ticket, draft.GetProperty("title").GetString()!, draft.GetProperty("body").GetString()!));
    }

    [Fact]
    public async Task Only_who_has_the_ticket_or_an_administrator_publishes_and_only_once_it_is_resolved()
    {
        var ticket = await OpenAsync("VPN", "It fails.");
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(ticket, _agent.Id));
        await StatusAsync(_agent, ticket, TicketStatus.InProgress);

        foreach (var attempt in new[] { await GetAsync(_agent, ticket, "/draft"), await PublishAsync(_agent, ticket) })
        {
            await Expect.ProblemAsync(HttpStatusCode.Conflict, "invalid_state", attempt);
        }

        Assert.False((await ArticleAsync(_agent, ticket)).GetProperty("canPublish").GetBoolean());
        await StatusAsync(_agent, ticket, TicketStatus.Resolved, "Renewed.");

        Assert.False((await ArticleAsync(_colleague, ticket)).GetProperty("canPublish").GetBoolean());
        foreach (var attempt in new[] { await GetAsync(_colleague, ticket, "/draft"), await PublishAsync(_colleague, ticket) })
        {
            await Expect.ProblemAsync(HttpStatusCode.Forbidden, "action_not_allowed", attempt);
        }

        var anonymous = _factory.CreateClient();
        foreach (var url in new[] { Url(ticket), Url(ticket) + "/draft" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await _requester.Client.GetAsync(url, Token)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, Token)).StatusCode);
            await Expect.ProblemAsync(HttpStatusCode.Forbidden, "access_token_not_accepted", await WithTokenAsync(HttpMethod.Get, url));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await PublishAsync(_requester, ticket)).StatusCode);
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "access_token_not_accepted", await WithTokenAsync(HttpMethod.Post, Url(ticket)));
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ticket_not_found", await PublishAsync(_admin, Guid.NewGuid()));
        Assert.Equal(0, await DocumentsAsync(ticket));

        // Closed, and by an administrator who does not have it.
        await StatusAsync(_requester, ticket, TicketStatus.Closed);
        await Expect.StatusAsync(HttpStatusCode.Created, await PublishAsync(_admin, ticket));
    }

    [Fact]
    public async Task A_ticket_has_one_article_even_when_two_requests_come_at_once()
    {
        var ticket = await ResolvedAsync();

        var answers = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(i => PublishAsync(i % 2 == 0 ? _agent : _admin, ticket, $"VPN {_tag} {i % 3}")));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Created);
        foreach (var answer in answers.Where(a => a.StatusCode != HttpStatusCode.Created))
        {
            await Expect.ProblemAsync(HttpStatusCode.Conflict, "kb_ticket_published", answer);
        }

        Assert.Equal(1, await DocumentsAsync(ticket));
        var again = await Expect.StatusAsync(HttpStatusCode.Conflict, await GetAsync(_agent, ticket, "/draft"));
        Assert.Equal("kb_ticket_published", again.GetProperty("code").GetString());
        Assert.StartsWith("VPN", again.GetProperty("documentTitle").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task After_the_document_is_deleted_the_ticket_can_be_published_again()
    {
        var ticket = await ResolvedAsync();
        var id = await PublishedAsync(ticket);

        // Reopened: the article stays, and staff still see it.
        await StatusAsync(_requester, ticket, TicketStatus.InProgress, "Again.");
        Assert.Equal(id, (await ArticleAsync(_agent, ticket)).GetProperty("document").GetProperty("id").GetGuid());
        await StatusAsync(_agent, ticket, TicketStatus.Resolved, "Renewed again.");

        var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/kb/documents/{id}");
        request.Headers.Add("X-XSRF-TOKEN", await _admin.Client.GetAntiforgeryTokenAsync());
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.Client.SendAsync(request, Token)).StatusCode);

        var article = await ArticleAsync(_agent, ticket);
        Assert.True(article.GetProperty("canPublish").GetBoolean());
        Assert.Equal(JsonValueKind.Null, article.GetProperty("document").ValueKind);
        Assert.NotEqual(id, await PublishedAsync(ticket));
    }

    [Fact]
    public async Task The_same_text_as_another_document_and_invalid_texts_are_refused()
    {
        var first = await PublishedAsync(await ResolvedAsync());
        var ticket = await ResolvedAsync();

        var same = await Expect.StatusAsync(HttpStatusCode.Conflict, await PublishAsync(_agent, ticket));
        Assert.Equal("kb_document_duplicate", same.GetProperty("code").GetString());
        Assert.Equal(first, same.GetProperty("documentId").GetGuid());

        foreach (var (title, body) in new[]
        {
            (" ", "Text."), ("Title", " "), ("Two\nlines", "Text."), (new string('t', 201), "Text."),
            ("Title", new string('b', 20_001)), ("Title", "a\0b"),
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await PublishAsync(_agent, ticket, title, body)).StatusCode);
        }

        Assert.Equal(0, await DocumentsAsync(ticket));
    }

    [Fact]
    public async Task A_ticket_closed_without_work_has_the_reason_as_its_resolution()
    {
        var ticket = await OpenAsync("VPN", "It fails.");
        await StatusAsync(_admin, ticket, TicketStatus.Closed, "Known fault: use the web client.");

        var draft = await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(_admin, ticket, "/draft"));

        Assert.Equal(
            "## Problem\n\nIt fails.\n\n## Resolution\n\nKnown fault: use the web client.\n",
            draft.GetProperty("body").GetString());
        Assert.Empty(draft.GetProperty("replaced").EnumerateArray());
    }

    /// <summary>
    /// ASP.NET Core writes the arguments of any action at the Trace level, which no configuration here turns on.
    /// </summary>
    private string[] LoggedWith(string text) =>
    [
        .. _logs.Entries.Where(entry => entry.Contains(text, StringComparison.Ordinal)
            && !entry.StartsWith("Trace Microsoft.", StringComparison.Ordinal)),
    ];

    private static string Url(Guid ticket) => $"/api/tickets/{ticket}/article";

    private static Task<HttpResponseMessage> GetAsync(Person person, Guid ticket, string path = "") =>
        person.Client.GetAsync(Url(ticket) + path, Token);

    private static async Task<JsonElement> ArticleAsync(Person person, Guid ticket) =>
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(person, ticket));

    private Task<HttpResponseMessage> PublishAsync(
        Person person, Guid ticket, string? title = null, string body = "Renew the lease.") =>
        person.SendAsync(HttpMethod.Post, Url(ticket), new { title = title ?? $"VPN {_tag}", body });

    private async Task<Guid> PublishedAsync(Guid ticket) =>
        (await Expect.StatusAsync(HttpStatusCode.Created, await PublishAsync(_agent, ticket)))
            .GetProperty("document").GetProperty("id").GetGuid();

    private async Task<Guid> OpenAsync(string title, string description)
    {
        var created = await Expect.StatusAsync(HttpStatusCode.Created, await _requester.SendAsync(
            HttpMethod.Post, "/api/tickets", new { title, description, categoryId = 2, priority = "Low" }));
        var id = created.GetProperty("id").GetGuid();
        _tickets.Add(id);
        return id;
    }

    /// <summary>Resolved by the agent, who has it.</summary>
    private async Task<Guid> ResolvedAsync()
    {
        var ticket = await OpenAsync($"VPN {Guid.NewGuid():N}"[..12], "It fails.");
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(ticket, _agent.Id));
        await StatusAsync(_agent, ticket, TicketStatus.InProgress);
        await StatusAsync(_agent, ticket, TicketStatus.Resolved, $"Renewed the lease. {_tag}");
        return ticket;
    }

    private static async Task StatusAsync(Person person, Guid ticket, TicketStatus status, string? comment = null) =>
        await Expect.StatusAsync(HttpStatusCode.OK, await person.StatusAsync(ticket, status, comment));

    private async Task<int> DocumentsAsync(Guid ticket)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().KbDocuments
            .CountAsync(d => d.SourceTicketId == ticket, Token);
    }

    private async Task<string> FileAsync(Guid document)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return Encoding.UTF8.GetString(await scope.ServiceProvider.GetRequiredService<AppDbContext>().KbDocumentFiles
            .Where(f => f.DocumentId == document).Select(f => f.Content).SingleAsync(Token));
    }

    /// <summary>An administrator's personal token, with every scope.</summary>
    private async Task<HttpResponseMessage> WithTokenAsync(HttpMethod method, string url)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<AccessTokenService>().CreatePersonalAsync(
            _admin.Id, "Article test", [.. AccessTokenScopes.All], TimeSpan.FromDays(1), Token);
        var request = new HttpRequestMessage(method, url)
        {
            Content = method == HttpMethod.Post
                ? new StringContent("""{"title":"T","body":"B"}""", Encoding.UTF8, "application/json")
                : null,
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token!.Token);
        return await _factory.CreateClient().SendAsync(request, Token);
    }
}
