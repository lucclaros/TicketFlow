using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// <c>GET /api/kb/search</c> (P3.1, T-017), with a stub AI service. The search itself is tested in the AI service,
/// against pgvector.
/// </summary>
[Collection(nameof(KnowledgeBaseApiTests))]
public sealed class KnowledgeBaseSearchTests : IAsyncLifetime
{
    private const string Url = "/api/kb/search";
    private const string ServiceKey = "search-test-service-key-0123456789-abcdef";

    private readonly StubAiService _stub = new();
    private readonly ApiFactory _factory;
    private readonly List<Guid> _documents = [];
    private Person _agent = null!;

    public KnowledgeBaseSearchTests() => _factory = new ApiFactory(
        TestDatabase.ConnectionString,
        settings: new Dictionary<string, string?>
        {
            ["AiService:BaseUrl"] = "http://ai.test",
            ["AiService:ServiceKey"] = ServiceKey,
        },
        aiService: _stub);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() =>
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Search Agent");

    public async ValueTask DisposeAsync()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().KbDocuments
                .Where(d => _documents.Contains(d.Id))
                .ExecuteDeleteAsync(CancellationToken.None);
        }

        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task Staff_get_the_passages_with_the_stored_title_and_search_both_audiences()
    {
        var staff = await AddDocumentAsync("Stored staff title", KbAudience.Staff);
        var everyone = await AddDocumentAsync("Stored public title", KbAudience.Everyone);
        var deleted = Guid.NewGuid();
        _stub.OnSearch = () => StubAiService.Answer(new
        {
            model = "fake-hashing",
            results = new[] { Passage(everyone, 0.81), Passage(deleted, 0.8), Passage(staff, 0.7) },
        });

        var body = await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(_agent.Client, "?q=%20reset%20link%20&limit=5"));

        var items = body.GetProperty("items").EnumerateArray().ToArray();
        // The deleted document is left out, and the title is the API's, not the one the AI service sent.
        Assert.Equal([everyone, staff], items.Select(i => i.GetProperty("documentId").GetGuid()));
        Assert.Equal(
            ["Stored public title", "Stored staff title"], items.Select(i => i.GetProperty("documentTitle").GetString()));
        Assert.Equal(["Everyone", "Staff"], items.Select(i => i.GetProperty("audience").GetString()));
        Assert.Equal(0.81, items[0].GetProperty("similarity").GetDouble());
        Assert.Equal("Reset > Link", items[0].GetProperty("heading").GetString());

        var (authorization, sent) = Assert.Single(_stub.Searches);
        Assert.Equal($"Bearer {ServiceKey}", authorization);
        Assert.Equal("reset link", sent.GetProperty("query").GetString());
        Assert.Equal(5, sent.GetProperty("topK").GetInt32());
        Assert.Equal(["Staff", "Everyone"], sent.GetProperty("audiences").EnumerateArray().Select(a => a.GetString()));
    }

    [Fact]
    public void Only_staff_may_read_staff_documents()
    {
        Assert.Equal(
            [KbAudience.Everyone], KbSearchController.AudiencesOf(new Actor(Guid.NewGuid(), Roles.Requester)));
        Assert.Equal(
            [KbAudience.Staff, KbAudience.Everyone],
            KbSearchController.AudiencesOf(new Actor(Guid.NewGuid(), Roles.Administrator)));
    }

    [Fact]
    public async Task Requesters_and_anonymous_users_do_not_search_and_a_token_needs_the_scope()
    {
        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Search Requester");
        var anonymous = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(anonymous, "?q=vpn")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await GetAsync(requester.Client, "?q=vpn")).StatusCode);

        var tickets = await TokenAsync(_agent, AccessTokenScopes.TicketsRead);
        var staffOnly = await TokenAsync(requester, AccessTokenScopes.KnowledgeBaseRead);
        await Expect.ProblemAsync(HttpStatusCode.Forbidden, "insufficient_scope", await GetAsync(anonymous, "?q=vpn", tickets));
        await Expect.ProblemAsync(HttpStatusCode.Forbidden, "staff_only", await GetAsync(anonymous, "?q=vpn", staffOnly));
        Assert.Empty(_stub.Searches);

        var knowledgeBase = await TokenAsync(_agent, AccessTokenScopes.KnowledgeBaseRead);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(anonymous, "?q=vpn", knowledgeBase)).StatusCode);
        Assert.Single(_stub.Searches);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?q=")]
    [InlineData("?q=%20%20")]
    [InlineData("?q=a%00b")]
    [InlineData("?q=vpn&limit=0")]
    [InlineData("?q=vpn&limit=21")]
    [InlineData("long")]
    public async Task An_invalid_search_answers_400(string query)
    {
        var response = await GetAsync(_agent.Client, query == "long" ? "?q=" + new string('x', 501) : query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(_stub.Searches);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "ai_unavailable")]
    [InlineData(HttpStatusCode.Unauthorized, "ai_rejected")]
    [InlineData(HttpStatusCode.InternalServerError, "ai_error")]
    [InlineData(HttpStatusCode.OK, "ai_error")]
    public async Task An_AI_service_that_fails_answers_503_with_a_code(HttpStatusCode status, string code)
    {
        // With 200, an answer without results.
        _stub.OnSearch = () => StubAiService.Answer(new { title = "secret detail" }, status);

        var response = await GetAsync(_agent.Client, "?q=vpn");

        await Expect.ProblemAsync(HttpStatusCode.ServiceUnavailable, code, response);
        Assert.DoesNotContain("secret detail", await response.Content.ReadAsStringAsync(Token));
    }

    [Fact]
    public async Task Without_an_AI_service_the_search_answers_503()
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString);
        var agent = await Person.SignInAsync(factory, Roles.SupportAgent, "Search Agent");

        await Expect.ProblemAsync(
            HttpStatusCode.ServiceUnavailable, "ai_not_configured", await GetAsync(agent.Client, "?q=vpn"));
    }

    private static object Passage(Guid document, double similarity) => new
    {
        chunkId = Guid.NewGuid(),
        documentId = document,
        title = "A title from the AI service",
        heading = "Reset > Link",
        page = (int?)null,
        text = "The link expires after one hour.",
        similarity,
    };

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, string query, string? token = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Url + query);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return await client.SendAsync(request, Token);
    }

    private async Task<string> TokenAsync(Person person, string scope)
    {
        await using var services = _factory.Services.CreateAsyncScope();
        return (await services.ServiceProvider.GetRequiredService<AccessTokenService>().CreatePersonalAsync(
            person.Id, "Search test", [scope], TimeSpan.FromDays(1), Token))!.Token;
    }

    private async Task<Guid> AddDocumentAsync(string title, KbAudience audience)
    {
        var document = new KbDocument
        {
            Id = Guid.CreateVersion7(),
            Title = title,
            Audience = audience,
            FileName = "search.md",
            ContentType = KbFiles.Markdown,
            SizeBytes = 1,
            FileHash = RandomNumberGenerator.GetBytes(32),
            Status = KbDocumentStatus.Ready,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await using var scope = _factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        database.KbDocuments.Add(document);
        await database.SaveChangesAsync(Token);
        _documents.Add(document.Id);
        return document.Id;
    }
}
