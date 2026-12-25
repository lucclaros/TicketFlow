using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.SimilarTickets;
using TicketFlow.Api.Infrastructure.Cli;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// Ticket embeddings and similar tickets (P2.5, T-028), with a stub AI service. Each test starts from an empty
/// queue, and has its own model name, so that it never compares its tickets with those of another test.
/// </summary>
[Collection(nameof(AiRunTests))]
public sealed class SimilarTicketsTests : IAsyncLifetime
{
    private const string ServiceKey = "similar-test-service-key-0123456789-abcdef";

    private readonly string _model = $"test-{Guid.NewGuid():N}";
    private readonly StubAiService _stub = new();
    private readonly CapturedLogs _logs = new();
    private readonly List<ApiFactory> _factories = [];
    private ApiFactory _factory = null!;
    private Person _agent = null!;
    private Person _requester = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await Sql.ExecuteAsync("""DELETE FROM ai."TicketEmbeddingJobs" """);
        _stub.OnEmbed = text => Embedding(text.Split('\n')[0] switch
        {
            "Printer jams" => (1, 0),
            "Printer jams again" => (0.98f, 0.2f),
            "Paper stuck" => (0.8f, 0.6f),
            "Zero" => (0, 0),
            _ => (0, 1),
        });
        _factory = NewFactory(enabled: true);
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex Agent");
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita Requester");
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var factory in _factories)
        {
            await factory.DisposeAsync();
        }
    }

    [Fact]
    public async Task A_new_ticket_is_embedded_and_a_near_duplicate_ranks_first()
    {
        var ticket = await OpenAsync(_requester, "Printer jams");
        var near = await OpenAsync(_requester, "Paper stuck");
        // Of another requester: support staff see every ticket.
        var duplicate = await OpenAsync(
            await Person.SignInAsync(_factory, Roles.Requester, "Omar Other"), "Printer jams again");
        var different = await OpenAsync(_requester, "VPN is down");
        await EmbeddedAsync(ticket, near, duplicate, different);

        var body = await SimilarAsync(ticket);

        Assert.True(body.GetProperty("ready").GetBoolean());
        var items = body.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal([duplicate, near], items.Select(i => i.GetProperty("id").GetGuid()));
        Assert.Equal([0.9798, 0.8], items.Select(i => i.GetProperty("similarity").GetDouble()));
        // No names of people: the runs read it too (R-001-11).
        Assert.Equal(
            ["id", "number", "title", "status", "categoryName", "similarity"],
            items[0].EnumerateObject().Select(p => p.Name));
        Assert.Equal("Printer jams again", items[0].GetProperty("title").GetString());
        Assert.Equal("Open", items[0].GetProperty("status").GetString());
        Assert.Equal("Software", items[0].GetProperty("categoryName").GetString());

        Assert.Equal(duplicate, Assert.Single((await SimilarAsync(ticket, "?limit=1")).GetProperty("items").EnumerateArray())
            .GetProperty("id").GetGuid());

        Assert.Contains(_stub.Embedded, sent => sent == ($"Bearer {ServiceKey}", "Printer jams\nIt fails."));
        Assert.Equal(0, await JobsAsync(ticket, near, duplicate, different));
    }

    [Fact]
    public async Task Vectors_of_another_model_and_zero_vectors_are_never_similar_until_embedded_again()
    {
        var ticket = await OpenAsync(_requester, "Printer jams");
        var zero = await OpenAsync(_requester, "Zero");
        var old = await OpenAsync(_requester, "Printer jams again");
        await EmbeddedAsync(ticket, zero, old);
        await Sql.ExecuteAsync($"""UPDATE ai."TicketEmbeddings" SET "Model" = 'old-{_model}' WHERE "TicketId" = '{old}'""");

        foreach (var id in new[] { ticket, zero, old })
        {
            var body = await SimilarAsync(id);
            Assert.True(body.GetProperty("ready").GetBoolean());
            Assert.Empty(body.GetProperty("items").EnumerateArray());
        }

        // The page cannot tell that from "none is similar", so the log says it, once per process (R-022-2).
        var warnings = _logs.Entries.Where(entry => entry.Contains("Run: tickets embed --all", StringComparison.Ordinal));
        var before = warnings.Count();
        await _factory.DisposeAsync();
        _factory = NewFactory(enabled: true);
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex Agent");
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita Requester");
        await EmbeddedAsync(await OpenAsync(_requester, "VPN is down"), await OpenAsync(_requester, "VPN is down"));
        await UntilAsync(() => Task.FromResult(warnings.Count() > before));
        Assert.Contains($"another model than {_model}", warnings.Last(), StringComparison.Ordinal);
        Assert.Equal(before + 1, warnings.Count());

        // What tickets embed --all queues, for this one only: the new vector takes the place of the old one.
        await Sql.ExecuteAsync(
            $"""INSERT INTO ai."TicketEmbeddingJobs" ("TicketId", "Attempts", "NextAttemptAt") VALUES ('{old}', 0, now())""");
        await UntilAsync(async () => await WithDatabaseAsync(
            db => db.TicketEmbeddings.AnyAsync(e => e.TicketId == old && e.Model == _model, Token)));
        Assert.Equal(old, Assert.Single((await SimilarAsync(ticket)).GetProperty("items").EnumerateArray())
            .GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Only_staff_see_similar_tickets_and_a_token_needs_the_scope()
    {
        // Not embedded: this API has no AI service, and creating a ticket works all the same.
        var factory = NewFactory(enabled: false);
        var requester = await Person.SignInAsync(factory, Roles.Requester, "Rita Requester");
        var ticket = await OpenAsync(requester, "Printer jams");
        var url = $"/api/tickets/{ticket}/similar";
        var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.Client.GetAsync(url, Token)).StatusCode);
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound,
            "ticket_not_found",
            await _agent.Client.GetAsync($"/api/tickets/{Guid.NewGuid()}/similar", Token));
        foreach (var limit in new[] { "0", "21", "x" })
        {
            Assert.Equal(
                HttpStatusCode.BadRequest, (await _agent.Client.GetAsync($"{url}?limit={limit}", Token)).StatusCode);
        }

        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden,
            "insufficient_scope",
            await WithTokenAsync(anonymous, url, _agent, AccessTokenScopes.KnowledgeBaseRead));
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden,
            "staff_only",
            await WithTokenAsync(anonymous, url, _requester, AccessTokenScopes.TicketsRead));
        await Expect.StatusAsync(
            HttpStatusCode.OK, await WithTokenAsync(anonymous, url, _agent, AccessTokenScopes.TicketsRead));
    }

    [Fact]
    public async Task Tickets_wait_while_the_service_is_down()
    {
        var embed = _stub.OnEmbed;
        _stub.OnEmbed = _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        var ticket = await OpenAsync(_requester, "Printer jams");
        await UntilAsync(() => Task.FromResult(!_stub.Embedded.IsEmpty));

        Assert.False((await SimilarAsync(ticket)).GetProperty("ready").GetBoolean());
        Assert.Equal(1, await JobsAsync(ticket));

        _stub.OnEmbed = embed;
        await EmbeddedAsync(ticket);
        Assert.Equal(0, await JobsAsync(ticket));
    }

    [Fact]
    public async Task A_ticket_that_cannot_be_embedded_waits_longer_and_does_not_hold_the_others()
    {
        var embed = _stub.OnEmbed;
        _stub.OnEmbed = text => text.StartsWith("Too short", StringComparison.Ordinal)
            ? StubAiService.Answer(new { model = _model, embedding = new[] { 1f, 2f } })
            : text.StartsWith("Refused", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.UnprocessableEntity)
                : embed(text);
        var bad = new[] { await OpenAsync(_requester, "Too short"), await OpenAsync(_requester, "Refused") };
        var good = await OpenAsync(_requester, "Printer jams");

        await EmbeddedAsync(good);
        await UntilAsync(async () => await WithDatabaseAsync(db => db.TicketEmbeddingJobs
            .CountAsync(j => bad.Contains(j.TicketId) && j.Attempts == 1, Token)) == 2);

        var next = await WithDatabaseAsync(db => db.TicketEmbeddingJobs
            .Where(j => bad.Contains(j.TicketId)).Select(j => j.NextAttemptAt).ToArrayAsync(Token));
        Assert.All(next, at => Assert.InRange(at - DateTimeOffset.UtcNow, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(61)));
        Assert.Equal(0, await WithDatabaseAsync(db => db.TicketEmbeddings.CountAsync(e => bad.Contains(e.TicketId), Token)));
    }

    [Fact]
    public async Task The_command_queues_the_tickets_without_an_embedding_or_all_of_them()
    {
        var embedded = await OpenAsync(_requester, "Printer jams");
        await EmbeddedAsync(embedded);
        // The rest without the embedder, which would take what the command queues.
        await _factory.DisposeAsync();
        var factory = NewFactory(enabled: false);
        var older = await OpenAsync(await Person.SignInAsync(factory, Roles.Requester, "Rita"), "Older");
        await Sql.ExecuteAsync($"""DELETE FROM ai."TicketEmbeddingJobs" WHERE "TicketId" = '{older}'""");

        Assert.Equal(2, await CommandAsync("tickets", "embed", "--everything"));
        Assert.Equal(0, await CommandAsync("tickets", "embed"));
        Assert.Equal((1, 0), (await JobsAsync(older), await JobsAsync(embedded)));

        await Sql.ExecuteAsync($"""UPDATE ai."TicketEmbeddingJobs" SET "Attempts" = 3 WHERE "TicketId" = '{older}'""");
        Assert.Equal(0, await CommandAsync("tickets", "embed", "--all"));
        Assert.Equal((1, 1), (await JobsAsync(older), await JobsAsync(embedded)));
        Assert.Equal(0, await WithDatabaseAsync(db => db.TicketEmbeddingJobs
            .Where(j => j.TicketId == older).Select(j => j.Attempts).SingleAsync(Token)));

        await Sql.ExecuteAsync("""DELETE FROM ai."TicketEmbeddingJobs" """);

        async Task<int> CommandAsync(params string[] args)
        {
            using var output = new StringWriter();
            return await TicketsCommand.RunAsync(args, factory.Services, TimeProvider.System, output);
        }
    }

    private HttpResponseMessage Embedding((float X, float Y) direction)
    {
        var values = new float[AiSchema.EmbeddingDimensions];
        (values[0], values[1]) = direction;
        return StubAiService.Answer(new { model = _model, embedding = values });
    }

    private ApiFactory NewFactory(bool enabled)
    {
        var factory = new ApiFactory(
            TestDatabase.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["TicketEmbeddings:Enabled"] = enabled ? "true" : "false",
                ["TicketEmbeddings:PollSeconds"] = "1",
                ["TicketEmbeddings:MinSimilarity"] = "0.7",
                ["AiService:BaseUrl"] = "http://ai.test",
                ["AiService:ServiceKey"] = ServiceKey,
            },
            aiService: _stub,
            logs: _logs);
        _factories.Add(factory);
        return factory;
    }

    private static async Task<Guid> OpenAsync(Person requester, string title)
    {
        var response = await requester.SendAsync(
            HttpMethod.Post, "/api/tickets", new { title, description = "It fails.", categoryId = 2, priority = "Low" });
        return (await Expect.StatusAsync(HttpStatusCode.Created, response)).GetProperty("id").GetGuid();
    }

    private async Task<JsonElement> SimilarAsync(Guid ticket, string query = "") => await Expect.StatusAsync(
        HttpStatusCode.OK, await _agent.Client.GetAsync($"/api/tickets/{ticket}/similar{query}", Token));

    private Task EmbeddedAsync(params Guid[] tickets) => UntilAsync(async () =>
        await WithDatabaseAsync(db => db.TicketEmbeddings.CountAsync(e => tickets.Contains(e.TicketId), Token))
            == tickets.Length);

    private Task<int> JobsAsync(params Guid[] tickets) =>
        WithDatabaseAsync(db => db.TicketEmbeddingJobs.CountAsync(j => tickets.Contains(j.TicketId), Token));

    private async Task<T> WithDatabaseAsync<T>(Func<AppDbContext, Task<T>> read)
    {
        await using var scope = _factories[^1].Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(50, Token);
        }

        Assert.Fail("It did not happen in 10 seconds.");
    }

    private async Task<HttpResponseMessage> WithTokenAsync(HttpClient client, string url, Person person, string scope)
    {
        await using var services = _factory.Services.CreateAsyncScope();
        var token = await services.ServiceProvider.GetRequiredService<AccessTokenService>().CreatePersonalAsync(
            person.Id, "Similar test", [scope], TimeSpan.FromDays(1), Token);
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token!.Token);
        return await client.SendAsync(request, Token);
    }
}
