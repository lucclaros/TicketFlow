using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// Who may call each endpoint (P7.2). <see cref="Matrix"/> has one line for every endpoint of the API: a new one fails
/// the first test until somebody decides its line, and the others then check it against every kind of caller.
/// </summary>
public sealed class AuthorizationMatrixTests : IAsyncLifetime
{
    private enum Callers
    {
        Anyone,
        SignedIn,
        Requesters,
        Staff,
        Administrators,
    }

    private sealed record Line(string Endpoint, Callers Callers, string? Scope = null)
    {
        public HttpMethod Method => new(Endpoint.Split(' ')[0]);

        public string Pattern => Endpoint.Split(' ')[1];

        public bool Writes => Method != HttpMethod.Get;

        public bool Allows(string? role) => Callers switch
        {
            Callers.Anyone => true,
            Callers.SignedIn => role is not null,
            Callers.Requesters => role == Roles.Requester,
            Callers.Staff => role is Roles.SupportAgent or Roles.Administrator,
            _ => role == Roles.Administrator,
        };
    }

    private const string Webhook = "POST api/integrations/github/webhook";
    private const string ServiceKey = "matrix-test-service-key-0123456789-abcdef";

    private static readonly Line[] Matrix =
    [
        new("GET api/health", Callers.Anyone),
        new("GET api/auth/antiforgery", Callers.Anyone),
        new("POST api/auth/register", Callers.Anyone),
        new("POST api/auth/login", Callers.Anyone),
        new("POST api/auth/logout", Callers.SignedIn),
        new("GET api/auth/me", Callers.SignedIn),
        new("GET api/categories", Callers.SignedIn, AccessTokenScopes.TicketsRead),
        new("GET api/dashboard/summary", Callers.SignedIn),
        new("GET api/agents", Callers.Staff),

        new("GET api/tickets", Callers.SignedIn, AccessTokenScopes.TicketsRead),
        new("POST api/tickets", Callers.Requesters),
        new("GET api/tickets/{id:guid}", Callers.SignedIn, AccessTokenScopes.TicketsRead),
        new("GET api/tickets/{id:guid}/history", Callers.SignedIn, AccessTokenScopes.TicketsRead),
        new("GET api/tickets/{id:guid}/comments", Callers.SignedIn, AccessTokenScopes.TicketsRead),
        new("POST api/tickets/{id:guid}/comments", Callers.SignedIn),
        new("POST api/tickets/{id:guid}/status", Callers.SignedIn),
        new("PUT api/tickets/{id:guid}/assignee", Callers.Staff),
        new("PUT api/tickets/{id:guid}/classification", Callers.Staff),
        new("GET api/tickets/{id:guid}/internal-notes", Callers.Staff),
        new("POST api/tickets/{id:guid}/internal-notes", Callers.Staff),
        new("GET api/tickets/{id:guid}/similar", Callers.Staff, AccessTokenScopes.TicketsRead),
        new("GET api/tickets/{id:guid}/github-issue", Callers.Staff),
        new("GET api/tickets/{id:guid}/escalation-notification", Callers.Staff),
        new("GET api/tickets/{id:guid}/article", Callers.Staff),
        new("GET api/tickets/{id:guid}/article/draft", Callers.Staff),
        new("POST api/tickets/{id:guid}/article", Callers.Staff),

        new("GET api/tickets/{ticketId:guid}/ai/runs", Callers.Staff),
        new("POST api/tickets/{ticketId:guid}/ai/runs", Callers.Staff),
        new("GET api/ai/runs", Callers.Staff),
        new("GET api/ai/runs/{id:guid}", Callers.Staff),
        new("GET api/ai/metrics", Callers.Staff),
        new("POST api/ai/proposals/{id:guid}/approve", Callers.Staff),
        new("POST api/ai/proposals/{id:guid}/reject", Callers.Staff),

        new("GET api/kb/search", Callers.Staff, AccessTokenScopes.KnowledgeBaseRead),
        new("POST api/kb/answers", Callers.Staff),
        new("GET api/kb/documents", Callers.Staff),
        new("GET api/kb/documents/{id:guid}", Callers.Staff),
        new("POST api/kb/documents", Callers.Administrators),
        new("DELETE api/kb/documents/{id:guid}", Callers.Administrators),
        new("POST api/kb/documents/{id:guid}/reindex", Callers.Administrators),

        new("GET api/access-tokens", Callers.Staff),
        new("POST api/access-tokens", Callers.Staff),
        new("DELETE api/access-tokens", Callers.Staff),
        new("DELETE api/access-tokens/{id:guid}", Callers.Staff),

        // Off in these tests, and then it does not exist. When it is on, a signature lets a request in.
        new(Webhook, Callers.Anyone),
    ];

    private const string Secret = "matrix-test-webhook-secret-0123456789";

    private readonly StubAiService _ai = new();
    private readonly ApiFactory _factory;
    private Person _requester = null!;
    private Person _agent = null!;
    private Person _admin = null!;

    public AuthorizationMatrixTests() => _factory = NewFactory();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex");
        _admin = await Person.SignInAsync(_factory, Roles.Administrator, "Ada");
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public void Every_endpoint_of_the_api_has_a_line()
    {
        var endpoints = Endpoints().Select(e => (e.Name, Scope: e.Scope)).OrderBy(e => e.Name, StringComparer.Ordinal);

        Assert.Equal(
            Matrix.Select(l => (l.Endpoint, l.Scope)).OrderBy(l => l.Endpoint, StringComparer.Ordinal), endpoints);
    }

    [Fact]
    public async Task Each_role_reaches_its_endpoints_and_no_other()
    {
        (string? Role, HttpClient Client)[] callers =
        [
            (null, _factory.CreateClient()),
            (Roles.Requester, _requester.Client),
            (Roles.SupportAgent, _agent.Client),
            (Roles.Administrator, _admin.Client),
        ];

        foreach (var (role, client) in callers)
        {
            // Signing out comes last: the calls after it would have no session.
            foreach (var line in Matrix.OrderBy(l => l.Pattern == "api/auth/logout"))
            {
                // A ticket, a document or a run that does not exist, and an empty body: nothing changes.
                var response = await SendAsync(client, line, Guid.NewGuid());
                var expected = line.Allows(role)
                    ? "let in"
                    : role is null ? "401" : "403";

                Assert.True(
                    expected == await OutcomeAsync(response),
                    $"{role ?? "Anonymous"}, {line.Endpoint}: expected {expected}, got {(int)response.StatusCode}.");
            }
        }
    }

    [Fact]
    public async Task Every_write_needs_an_antiforgery_token()
    {
        foreach (var line in Matrix.Where(l => l.Writes && l.Endpoint != Webhook))
        {
            var person = line.Callers == Callers.Requesters ? _requester : _admin;

            var response = await SendAsync(person.Client, line, Guid.NewGuid(), antiforgery: false);

            Assert.True(HttpStatusCode.BadRequest == response.StatusCode, $"{line.Endpoint}: {response.StatusCode}");
            Assert.Equal("antiforgery_failed", await CodeAsync(response));
        }
    }

    [Theory]
    [InlineData(AccessTokenScopes.TicketsRead, false)]
    [InlineData(AccessTokenScopes.TicketsRead, true)]
    [InlineData(AccessTokenScopes.KnowledgeBaseRead, false)]
    [InlineData(AccessTokenScopes.KnowledgeBaseRead, true)]
    public async Task A_token_reaches_the_endpoints_of_its_scope_and_no_other(string scope, bool ofRun)
    {
        // An administrator's: the role would open everything that the token must not.
        var token = await TokenAsync(_admin, scope, ofRun);

        foreach (var line in Matrix)
        {
            var response = await SendAsync(_factory.CreateClient(), line, Guid.NewGuid(), bearer: token);

            var expected = line.Scope == scope
                ? "let in"
                : line.Scope is null ? "access_token_not_accepted" : "insufficient_scope";
            var code = await CodeAsync(response);
            var outcome = code is "access_token_not_accepted" or "insufficient_scope"
                ? code
                : await OutcomeAsync(response);
            Assert.True(expected == outcome, $"{line.Endpoint}: expected {expected}, got {outcome}.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_requester_gets_nothing_with_a_token(bool ofRun)
    {
        // The application creates none for them. This one is as if they had lost the staff role.
        foreach (var scope in AccessTokenScopes.All)
        {
            var token = await TokenAsync(_requester, scope, ofRun);
            foreach (var line in Matrix.Where(l => l.Scope == scope))
            {
                var response = await SendAsync(_factory.CreateClient(), line, Guid.NewGuid(), bearer: token);
                await Expect.ProblemAsync(HttpStatusCode.Forbidden, "staff_only", response);
            }
        }
    }

    [Fact]
    public async Task The_service_key_opens_nothing_in_the_api()
    {
        foreach (var line in Matrix.Where(l => l.Callers != Callers.Anyone))
        {
            // With the session of an administrator too: the header alone counts.
            var response = await SendAsync(_admin.Client, line, Guid.NewGuid(), bearer: ServiceKey);

            Assert.True(HttpStatusCode.Unauthorized == response.StatusCode, $"{line.Endpoint}: {response.StatusCode}");
        }
    }

    [Fact]
    public async Task Only_a_signature_opens_the_webhook()
    {
        await using var factory = NewFactory(new()
        {
            ["GitHub:Mode"] = "Live",
            ["GitHub:Repository"] = "example/matrix",
            ["GitHub:Token"] = "matrix-test-token",
            ["GitHub:WebhookSecret"] = Secret,
        });
        var admin = await Person.SignInAsync(factory, Roles.Administrator, "Ada");
        var line = Matrix.Single(l => l.Endpoint == Webhook);

        foreach (var client in new[] { factory.CreateClient(), admin.Client })
        {
            await Expect.ProblemAsync(
                HttpStatusCode.Unauthorized, "github_signature_invalid", await SendAsync(client, line, Guid.NewGuid()));
        }

        await Expect.ProblemAsync(
            HttpStatusCode.Unauthorized,
            "github_signature_invalid",
            await SendAsync(factory.CreateClient(), line, Guid.NewGuid(), bearer: ServiceKey));

        var signed = new HttpRequestMessage(HttpMethod.Post, "/" + line.Pattern) { Content = new StringContent("{}") };
        signed.Headers.Add("X-GitHub-Event", "ping");
        signed.Headers.Add("X-GitHub-Delivery", Guid.NewGuid().ToString());
        signed.Headers.Add(
            "X-Hub-Signature-256",
            "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), "{}"u8)));
        Assert.Equal(
            HttpStatusCode.NoContent, (await factory.CreateClient().SendAsync(signed, Token)).StatusCode);
    }

    [Fact]
    public async Task Another_requester_never_reaches_a_ticket()
    {
        var ticket = await _requester.OpenTicketAsync();
        var stranger = await Person.SignInAsync(_factory, Roles.Requester, "Sam");
        var before = (await _requester.TicketAsync(ticket)).GetRawText();
        var lines = Matrix.Where(l => l.Pattern.StartsWith("api/tickets/{", StringComparison.Ordinal)).ToArray();
        Assert.True(lines.Length > 15);

        foreach (var line in lines)
        {
            object body = line.Pattern.EndsWith("/comments", StringComparison.Ordinal)
                ? new { body = "Mine now.", version = 1 }
                : new { status = "Closed", comment = "Mine now.", version = 1 };
            var response = await SendAsync(stranger.Client, line, ticket, body: body);

            var expected = line.Allows(Roles.Requester) ? HttpStatusCode.NotFound : HttpStatusCode.Forbidden;
            Assert.True(expected == response.StatusCode, $"{line.Endpoint}: {response.StatusCode}");
            Assert.DoesNotContain("Cannot sign in", await response.Content.ReadAsStringAsync(Token));
        }

        Assert.Equal(before, (await _requester.TicketAsync(ticket)).GetRawText());
    }

    [Fact]
    public void What_can_cost_a_model_call_or_guess_a_password_has_a_limit()
    {
        Assert.Equal(
            [
                "GET api/kb/search",
                "POST api/auth/login",
                "POST api/auth/register",
                "POST api/kb/answers",
                "POST api/tickets/{ticketId:guid}/ai/runs",
            ],
            Endpoints().Where(e => e.Limited).Select(e => e.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Searches_are_limited_per_user_whatever_they_sign_in_with()
    {
        await using var factory = NewFactory(new() { ["RateLimiting:KnowledgeBaseSearchesPerMinute"] = "2" });
        var agent = await Person.SignInAsync(factory, Roles.SupportAgent, "Alex");
        var colleague = await Person.SignInAsync(factory, Roles.SupportAgent, "Cory");
        string[] tokens = [await PersonalTokenAsync(factory, agent, "one"), await PersonalTokenAsync(factory, agent, "two")];
        const string url = "/api/kb/search?q=printer";

        var first = await agent.Client.GetAsync(url, Token);
        var second = await GetAsync(factory, url, tokens[0]);
        var refused = await GetAsync(factory, url, tokens[1]);

        Assert.NotEqual(HttpStatusCode.TooManyRequests, first.StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(
            HttpStatusCode.TooManyRequests, (await agent.Client.GetAsync(url, Token)).StatusCode);
        Assert.NotEqual(
            HttpStatusCode.TooManyRequests, (await colleague.Client.GetAsync(url, Token)).StatusCode);
    }

    private ApiFactory NewFactory(Dictionary<string, string?>? extra = null) => new(
        TestDatabase.ConnectionString,
        settings: new Dictionary<string, string?>(extra ?? [])
        {
            ["AiService:BaseUrl"] = "http://ai.test",
            ["AiService:ServiceKey"] = ServiceKey,
        },
        aiService: _ai);

    private IEnumerable<(string Name, string? Scope, bool Limited)> Endpoints() =>
        from endpoint in _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        from method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [HttpMethods.Get]
        select (
            $"{method} {endpoint.RoutePattern.RawText!.Trim('/')}",
            endpoint.Metadata.GetMetadata<AccessTokenScopeAttribute>()?.Scope,
            endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>() is not null);

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client, Line line, Guid id, bool antiforgery = true, object? body = null, string? bearer = null)
    {
        var path = "/" + Regex.Replace(line.Pattern, @"\{[^}]*\}", id.ToString());
        var request = new HttpRequestMessage(line.Method, path);
        if (line.Writes)
        {
            // The upload takes a form, and anything else gets 415 before the user is looked at. This one has no file.
            request.Content = line.Endpoint == "POST api/kb/documents"
                ? new MultipartFormDataContent { { new StringContent("A title"), "title" } }
                : JsonContent.Create(body ?? new { });
            if (antiforgery && bearer is null)
            {
                request.Headers.Add("X-XSRF-TOKEN", await client.GetAntiforgeryTokenAsync());
            }
        }

        if (bearer is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        return await client.SendAsync(request, Token);
    }

    /// <summary>A personal token, or one of a run, which the application makes only when it sends the run.</summary>
    private async Task<string> TokenAsync(Person person, string scope, bool ofRun)
    {
        if (!ofRun)
        {
            return await PersonalTokenAsync(_factory, person, "matrix", scope);
        }

        var run = await AiRunRows.SucceededAsync(_factory, person.Id, await _requester.OpenTicketAsync());
        await using var services = _factory.Services.CreateAsyncScope();
        var created = await services.ServiceProvider.GetRequiredService<AccessTokenService>().CreateDelegatedAsync(
            person.Id, run, [scope], TimeSpan.FromMinutes(5), Token);
        return created.Token;
    }

    /// <summary>A refusal by role has no code. One with a code comes from the endpoint itself, which let it in.</summary>
    private static async Task<string> OutcomeAsync(HttpResponseMessage response) => response.StatusCode switch
    {
        HttpStatusCode.Unauthorized when await CodeAsync(response) is null => "401",
        HttpStatusCode.Forbidden when await CodeAsync(response) is null => "403",
        _ => "let in",
    };

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Token);
        return text.StartsWith('{') && JsonDocument.Parse(text).RootElement.TryGetProperty("code", out var code)
            ? code.GetString()
            : null;
    }

    private static async Task<string> PersonalTokenAsync(
        ApiFactory factory, Person person, string name, string scopeName = AccessTokenScopes.KnowledgeBaseRead)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<AccessTokenService>().CreatePersonalAsync(
            person.Id, name, [scopeName], TimeSpan.FromDays(1), Token);
        return created!.Token;
    }

    private static Task<HttpResponseMessage> GetAsync(ApiFactory factory, string url, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return factory.CreateClient().SendAsync(request, Token);
    }
}
