using System.Buffers.Text;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// Access tokens (AD-02, P1.3). The test database is shared, so these tests mark their ticket titles and
/// search for the mark: staff see the tickets of all tests.
/// </summary>
public sealed class AccessTokenTests : IAsyncLifetime
{
    private static readonly string[] TicketsRead = [AccessTokenScopes.TicketsRead];

    // Whole seconds, so that times survive PostgreSQL's microseconds unchanged.
    private readonly MovableClock _clock =
        new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
    private readonly CapturedLogs _logs = new();
    private readonly ApiFactory _factory;
    private readonly string _mark = Guid.NewGuid().ToString("N");
    private Person _requester = null!;
    private Person _agent = null!;
    private Person _colleague = null!;
    private Person _admin = null!;
    private Guid _ticket;

    public AccessTokenTests() =>
        _factory = new ApiFactory(TestDatabase.ConnectionString, clock: _clock, logs: _logs);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private string ListUrl => $"/api/tickets?search={_mark}";

    public async ValueTask InitializeAsync()
    {
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex");
        _colleague = await Person.SignInAsync(_factory, Roles.SupportAgent, "Cory");
        _admin = await Person.SignInAsync(_factory, Roles.Administrator, "Ada");

        _ticket = await OpenTicketAsync("printer");
        await OpenTicketAsync("laptop");
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.AssignAsync(_ticket, _agent.Id));
        await Expect.StatusAsync(HttpStatusCode.Created, await _agent.CommentAsync(_ticket, "Looking into it."));
    }

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task A_delegated_token_reads_what_its_user_reads_through_the_same_endpoints()
    {
        string[] urls =
        [
            ListUrl,
            $"{ListUrl}&assignment=Mine",
            $"/api/tickets/{_ticket}",
            $"/api/tickets/{_ticket}/history",
            $"/api/tickets/{_ticket}/comments",
        ];

        var tokens = new Dictionary<Person, string>();
        foreach (var person in new[] { _agent, _colleague, _admin })
        {
            tokens[person] = (await DelegatedAsync(person)).Token;
            foreach (var url in urls)
            {
                var bySession = await ReadAsync(await person.Client.GetAsync(url, Token));
                var byToken = await ReadAsync(await GetAsync(_factory.CreateClient(), url, tokens[person]));

                Assert.Equal(HttpStatusCode.OK, bySession.Status);
                Assert.Equal(bySession, byToken);
            }
        }

        // Each token acts as its own user: the queue, "Mine" and the actions follow the user.
        Assert.Equal(2, (await JsonAsync(tokens[_colleague], ListUrl)).GetProperty("totalCount").GetInt32());
        Assert.Equal([_ticket], await IdsAsync(tokens[_agent], $"{ListUrl}&assignment=Mine"));
        Assert.Empty(await IdsAsync(tokens[_colleague], $"{ListUrl}&assignment=Mine"));
        Assert.True(await CanCommentAsync(tokens[_agent]));
        Assert.False(await CanCommentAsync(tokens[_colleague]));
        Assert.True(await CanCommentAsync(tokens[_admin]));
    }

    [Fact]
    public async Task Unknown_expired_revoked_and_malformed_tokens_get_401()
    {
        var client = _factory.CreateClient();
        var expiring = await DelegatedAsync(_agent, lifetime: TimeSpan.FromMinutes(10));
        var revoked = await DelegatedAsync(_agent);
        var kept = await DelegatedAsync(_agent, lifetime: TimeSpan.FromHours(1));

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<AccessTokenService>();
            Assert.True(await service.RevokeAsync(revoked.Id, Token));
            Assert.False(await service.RevokeAsync(revoked.Id, Token));
        }

        _clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, expiring.Token));
        _clock.Advance(TimeSpan.FromSeconds(1));

        string[] invalid =
        [
            expiring.Token,
            revoked.Token,
            "tfd_" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32)),
            kept.Token[..^1],
            kept.Token + "A",
            kept.Token.ToUpperInvariant(),
        ];

        foreach (var token in invalid)
        {
            var response = await GetAsync(client, ListUrl, token);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Bearer error=\"invalid_token\"", Challenge(response));
        }

        // Not a bearer token at all.
        foreach (var header in new[] { "Basic dXNlcjpwYXNzd29yZA==", "Bearer", kept.Token })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, ListUrl);
            Assert.True(request.Headers.TryAddWithoutValidation("Authorization", header));
            var response = await client.SendAsync(request, Token);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("Bearer", Challenge(response));
        }

        // Two credentials are not one, even when one of them is valid.
        var twice = new HttpRequestMessage(HttpMethod.Get, ListUrl);
        Assert.True(twice.Headers.TryAddWithoutValidation(
            "Authorization", [$"Bearer {kept.Token}", $"Bearer {kept.Token}"]));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(twice, Token)).StatusCode);

        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, kept.Token));
    }

    [Fact]
    public async Task A_token_follows_the_current_role_of_its_user()
    {
        var client = _factory.CreateClient();
        var token = (await DelegatedAsync(_agent)).Token;
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, token));

        // Demoted: refused at once, without waiting for a session to be checked again.
        await ChangeRolesAsync(_agent, remove: Roles.SupportAgent, add: Roles.Requester);
        await Expect.ProblemAsync(HttpStatusCode.Forbidden, "staff_only", await GetAsync(client, ListUrl, token));
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "staff_only", await GetAsync(client, $"/api/tickets/{_ticket}", token));

        await ChangeRolesAsync(_agent, remove: Roles.Requester, add: Roles.SupportAgent);
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, token));

        // An account with two roles is not a valid account, whatever the roles are.
        await ChangeRolesAsync(_agent, remove: null, add: Roles.Administrator);
        await Expect.ProblemAsync(HttpStatusCode.Forbidden, "staff_only", await GetAsync(client, ListUrl, token));

        // Requesters cannot use tokens at all: AI features are for staff (AD-04).
        var requesterToken = (await DelegatedAsync(_requester)).Token;
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "staff_only", await GetAsync(client, $"/api/tickets/{_ticket}", requesterToken));
    }

    [Fact]
    public async Task Only_reads_that_opt_in_accept_a_token()
    {
        var token = (await DelegatedAsync(_admin, [.. AccessTokenScopes.All])).Token;
        var client = _factory.CreateClient();
        var endpoints = _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .ToArray();
        var optedIn = new List<string>();
        var refused = 0;

        foreach (var endpoint in endpoints)
        {
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [HttpMethods.Get];
            var pattern = endpoint.RoutePattern.RawText!.Trim('/');

            if (endpoint.Metadata.GetMetadata<AccessTokenScopeAttribute>() is not null)
            {
                Assert.Equal([HttpMethods.Get], methods);
                optedIn.Add(pattern);
                continue;
            }

            var path = "/" + Regex.Replace(
                pattern, @"\{[^}]*\}", parameter => parameter.Value.Contains(":guid") ? _ticket.ToString() : "x");

            foreach (var method in methods)
            {
                var request = new HttpRequestMessage(new HttpMethod(method), path)
                {
                    Content = method == HttpMethods.Get ? null : JsonContent.Create(new { }),
                };
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

                await Expect.ProblemAsync(
                    HttpStatusCode.Forbidden, "access_token_not_accepted", await client.SendAsync(request, Token));
                refused++;
            }
        }

        Assert.Equal(
            [
                "api/categories",
                "api/kb/search",
                "api/tickets",
                "api/tickets/{id:guid}",
                "api/tickets/{id:guid}/comments",
                "api/tickets/{id:guid}/history",
                "api/tickets/{id:guid}/similar",
            ],
            optedIn.Order(StringComparer.Ordinal));
        Assert.True(refused >= 10, $"Only {refused} requests were refused: the endpoints were not all found.");

        // Writes stay cookie-only, so the token changed nothing.
        Assert.Single(await _agent.CommentsAsync(_ticket));
    }

    [Fact]
    public async Task A_token_needs_the_scope_of_the_endpoint()
    {
        var token = (await DelegatedAsync(_agent, [AccessTokenScopes.KnowledgeBaseRead])).Token;

        var response = await GetAsync(_factory.CreateClient(), ListUrl, token);

        await Expect.ProblemAsync(HttpStatusCode.Forbidden, "insufficient_scope", response);
        Assert.Equal("Bearer error=\"insufficient_scope\", scope=\"tickets:read\"", Challenge(response));
    }

    [Fact]
    public async Task A_request_with_a_session_and_a_token_is_the_token_user_only()
    {
        var agentToken = (await DelegatedAsync(_agent)).Token;
        var requesterToken = (await DelegatedAsync(_requester)).Token;

        // A requester's session with an agent's token reads as the agent, and only as the agent.
        Assert.Equal(
            await ReadAsync(await _agent.Client.GetAsync(ListUrl, Token)),
            await ReadAsync(await GetAsync(_requester.Client, ListUrl, agentToken)));

        // A staff session does not make up for a token that is invalid or refused, or for another kind of
        // credential: with an Authorization header, the session is not read at all.
        Assert.Equal(
            HttpStatusCode.Unauthorized, (await GetAsync(_admin.Client, ListUrl, agentToken + "A")).StatusCode);
        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "staff_only", await GetAsync(_admin.Client, ListUrl, requesterToken));

        var basic = new HttpRequestMessage(HttpMethod.Get, ListUrl);
        basic.Headers.Authorization = new AuthenticationHeaderValue("Basic", "dXNlcjpwYXNzd29yZA==");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _admin.Client.SendAsync(basic, Token)).StatusCode);

        // Nor do a session and its antiforgery token let a token write.
        var write = new HttpRequestMessage(HttpMethod.Post, $"/api/tickets/{_ticket}/comments")
        {
            Content = JsonContent.Create(
                new { body = "Written with a token", version = await _agent.VersionAsync(_ticket) }),
        };
        write.Headers.Add("X-XSRF-TOKEN", await _agent.Client.GetAntiforgeryTokenAsync());
        write.Headers.Authorization = new AuthenticationHeaderValue("Bearer", agentToken);

        await Expect.ProblemAsync(
            HttpStatusCode.Forbidden, "access_token_not_accepted", await _agent.Client.SendAsync(write, Token));
        Assert.Single(await _agent.CommentsAsync(_ticket));
    }

    [Fact]
    public async Task Only_the_hash_of_a_token_is_stored()
    {
        var delegated = await DelegatedAsync(_agent);
        var personal = await PersonalAsync(_admin, "  Desktop MCP client  ");

        foreach (var (created, prefix) in new[] { (delegated, "tfd_"), (personal, "tfp_") })
        {
            Assert.StartsWith(prefix, created.Token, StringComparison.Ordinal);
            Assert.Equal(32, Base64Url.DecodeFromChars(created.Token.AsSpan(prefix.Length)).Length);
            Assert.DoesNotContain(created.Token, created.ToString(), StringComparison.Ordinal);

            var stored = await StoredAsync(created.Id);
            Assert.Equal(SHA256.HashData(Encoding.UTF8.GetBytes(created.Token)), stored.Hash);
            Assert.Equal(0, await Rows.ContainingAsync(created.Token[prefix.Length..]));
        }

        // The search does find what is stored.
        Assert.True(await Rows.ContainingAsync(_mark) > 0);

        var storedPersonal = await StoredAsync(personal.Id);
        Assert.Equal(AccessTokenKind.Personal, storedPersonal.Kind);
        Assert.Equal("Desktop MCP client", storedPersonal.Name);
        Assert.Null(storedPersonal.RunId);
        Assert.Equal(TicketsRead, storedPersonal.Scopes);
        Assert.Equal(_clock.GetUtcNow() + TimeSpan.FromDays(30), storedPersonal.ExpiresAt);
        Assert.Equal(personal.ExpiresAt, storedPersonal.ExpiresAt);
    }

    [Fact]
    public async Task Tokens_never_appear_in_the_logs()
    {
        var client = _factory.CreateClient();
        var used = await DelegatedAsync(_agent);
        var refused = await DelegatedAsync(_requester);
        var revoked = await DelegatedAsync(_colleague);

        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, used.Token));
        await Expect.StatusAsync(
            HttpStatusCode.OK, await GetAsync(client, $"/api/tickets/{_ticket}/comments", used.Token));
        await Expect.StatusAsync(HttpStatusCode.Forbidden, await GetAsync(client, "/api/agents", used.Token));
        await Expect.StatusAsync(HttpStatusCode.Forbidden, await GetAsync(client, ListUrl, refused.Token));
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, ListUrl, used.Token + "A")).StatusCode);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AccessTokenService>().RevokeAsync(revoked.Id, Token);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, ListUrl, revoked.Token)).StatusCode);

        // The capture sees the handler's lines and the database commands, which are below Information.
        Assert.Contains(
            _logs.Entries, entry => entry.Contains(nameof(AccessTokenAuthenticationHandler), StringComparison.Ordinal));
        Assert.Contains(
            _logs.Entries, entry => entry.StartsWith("Debug Microsoft.EntityFrameworkCore", StringComparison.Ordinal));

        foreach (var created in new[] { used, refused, revoked })
        {
            var secret = created.Token[4..];
            Assert.DoesNotContain(_logs.Entries, entry => entry.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Staff_create_list_and_revoke_their_own_tokens()
    {
        var client = _factory.CreateClient();
        var response = await CreateAsync(_agent, new { name = "  Desktop  ", scopes = TicketsRead, expiresInDays = 90 });
        Assert.True(response.Headers.CacheControl!.NoStore);
        var created = await Expect.StatusAsync(HttpStatusCode.Created, response);
        var token = created.GetProperty("token").GetString()!;
        Assert.StartsWith("tfp_", token, StringComparison.Ordinal);
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, token));

        // The list never repeats the value, and each person sees only their own.
        var list = await _agent.Client.GetStringAsync("/api/access-tokens", Token);
        Assert.DoesNotContain(token, list, StringComparison.Ordinal);
        Assert.DoesNotContain("hash", list, StringComparison.OrdinalIgnoreCase);
        var item = Assert.Single(JsonDocument.Parse(list).RootElement.EnumerateArray());
        Assert.Equal("Desktop", item.GetProperty("name").GetString());
        Assert.Equal(TicketsRead, item.GetProperty("scopes").EnumerateArray().Select(scope => scope.GetString()));
        Assert.Equal(_clock.GetUtcNow() + TimeSpan.FromDays(90), item.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.False(item.GetProperty("expired").GetBoolean());
        Assert.Equal("[]", await _admin.Client.GetStringAsync("/api/access-tokens", Token));

        // Nobody else can revoke it, administrators included.
        var url = $"/api/access-tokens/{created.GetProperty("id").GetGuid()}";
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "access_token_not_found", await RevokeAsync(_admin, url));
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, token));

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(_agent, url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, ListUrl, token)).StatusCode);
        Assert.Equal("[]", await _agent.Client.GetStringAsync("/api/access-tokens", Token));
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "access_token_not_found", await RevokeAsync(_agent, url));

        var secret = token[4..];
        Assert.DoesNotContain(_logs.Entries, entry => entry.Contains(secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Revoking_all_ends_the_personal_tokens_of_one_person_only()
    {
        var client = _factory.CreateClient();
        var first = await PersonalAsync(_agent, "One");
        var second = await PersonalAsync(_agent, "Two");
        var others = await PersonalAsync(_colleague, "Theirs");
        var run = await DelegatedAsync(_agent, lifetime: TimeSpan.FromDays(60));

        Assert.Equal(HttpStatusCode.NoContent, (await RevokeAsync(_agent, "/api/access-tokens")).StatusCode);

        foreach (var revoked in new[] { first, second })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, ListUrl, revoked.Token)).StatusCode);
        }

        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, others.Token));
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, run.Token));

        // A run's token is not one of its user's own, so neither its list nor its ID gives access to it.
        Assert.Equal("[]", await _agent.Client.GetStringAsync("/api/access-tokens", Token));
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "access_token_not_found", await RevokeAsync(_agent, $"/api/access-tokens/{run.Id}"));

        // An expired token stays in the list, so that its owner learns why a client stopped working.
        await PersonalAsync(_agent, "Short", TimeSpan.FromMinutes(1));
        _clock.Advance(TimeSpan.FromMinutes(1));
        var list = await _agent.Client.GetFromJsonAsync<JsonElement>("/api/access-tokens", Token);
        Assert.True(Assert.Single(list.EnumerateArray()).GetProperty("expired").GetBoolean());
    }

    [Fact]
    public async Task Requesters_and_invalid_requests_create_no_token()
    {
        var valid = new { name = "Desktop", scopes = TicketsRead, expiresInDays = 1 };

        Assert.Equal(HttpStatusCode.Forbidden, (await CreateAsync(_requester, valid)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden, (await _requester.Client.GetAsync("/api/access-tokens", Token)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await _factory.CreateClient().GetAsync("/api/access-tokens", Token)).StatusCode);
        await Expect.ProblemAsync(
            HttpStatusCode.BadRequest,
            "antiforgery_failed",
            await _agent.Client.PostAsJsonAsync("/api/access-tokens", valid, Token));

        (string Field, object Body)[] invalid =
        [
            ("name", new { scopes = TicketsRead, expiresInDays = 1 }),
            ("name", new { name = "  ", scopes = TicketsRead, expiresInDays = 1 }),
            ("name", new { name = new string('n', 101), scopes = TicketsRead, expiresInDays = 1 }),
            ("name", new { name = "two\nlines", scopes = TicketsRead, expiresInDays = 1 }),
            ("scopes", new { name = "Desktop", expiresInDays = 1 }),
            ("scopes", new { name = "Desktop", scopes = Array.Empty<string>(), expiresInDays = 1 }),
            ("scopes", new { name = "Desktop", scopes = new string?[] { null }, expiresInDays = 1 }),
            ("scopes", new { name = "Desktop", scopes = new[] { "tickets:read", "tickets:write" }, expiresInDays = 1 }),
            ("ExpiresInDays", new { name = "Desktop", scopes = TicketsRead }),
            ("ExpiresInDays", new { name = "Desktop", scopes = TicketsRead, expiresInDays = 0 }),
            ("ExpiresInDays", new { name = "Desktop", scopes = TicketsRead, expiresInDays = 91 }),
        ];
        foreach (var (field, body) in invalid)
        {
            var problem = await Expect.StatusAsync(HttpStatusCode.BadRequest, await CreateAsync(_agent, body));
            Assert.Equal([field], problem.GetProperty("errors").EnumerateObject().Select(error => error.Name));
        }

        Assert.Equal("[]", await _agent.Client.GetStringAsync("/api/access-tokens", Token));
    }

    [Fact]
    public async Task A_person_has_a_limited_number_of_tokens_even_when_they_ask_for_several_at_once()
    {
        for (var i = 0; i < AccessTokenService.MaxPersonalPerUser - 1; i++)
        {
            await PersonalAsync(_agent, $"Token {i}");
        }

        var body = new { name = "Last", scopes = TicketsRead, expiresInDays = 1 };
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => CreateAsync(_agent, body)));

        Assert.Single(answers, answer => answer.StatusCode == HttpStatusCode.Created);
        foreach (var refused in answers.Where(answer => answer.StatusCode != HttpStatusCode.Created))
        {
            await Expect.ProblemAsync(HttpStatusCode.Conflict, "access_token_limit", refused);
        }

        await Expect.StatusAsync(HttpStatusCode.Created, await CreateAsync(_colleague, body));
    }

    [Fact]
    public async Task The_service_refuses_invalid_tokens_and_revokes_by_run()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<AccessTokenService>();
        var lifetime = TimeSpan.FromMinutes(15);

        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateDelegatedAsync(_agent.Id, Guid.NewGuid(), [], lifetime, Token));
        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreateDelegatedAsync(_agent.Id, Guid.NewGuid(), ["tickets:write"], lifetime, Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.CreateDelegatedAsync(_agent.Id, Guid.NewGuid(), TicketsRead, TimeSpan.Zero, Token));
        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreatePersonalAsync(_agent.Id, "   ", TicketsRead, lifetime, Token));
        await Assert.ThrowsAsync<ArgumentException>(
            () => service.CreatePersonalAsync(_agent.Id, new string('n', 101), TicketsRead, lifetime, Token));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => service.CreatePersonalAsync(
                _agent.Id, "CI", TicketsRead, TimeSpan.FromDays(90) + TimeSpan.FromSeconds(1), Token));

        var run = await AiRunRows.SucceededAsync(_factory, _agent.Id, _ticket);
        var first = await service.CreateDelegatedAsync(_agent.Id, run, TicketsRead, lifetime, Token);
        var second = await service.CreateDelegatedAsync(_agent.Id, run, TicketsRead, lifetime, Token);
        var otherRun = await service.CreateDelegatedAsync(
            _agent.Id, await AiRunRows.SucceededAsync(_factory, _agent.Id, _ticket), TicketsRead, lifetime, Token);

        Assert.Equal(2, await service.RevokeForRunAsync(run, Token));
        Assert.Equal(0, await service.RevokeForRunAsync(run, Token));

        var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, ListUrl, first.Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await GetAsync(client, ListUrl, second.Token)).StatusCode);
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(client, ListUrl, otherRun.Token));
        Assert.Equal(run, (await StoredAsync(first.Id)).RunId);
    }

    [Fact]
    public async Task The_database_refuses_tokens_whose_kind_and_fields_disagree()
    {
        var run = await AiRunRows.SucceededAsync(_factory, _agent.Id, _ticket);

        // A check whose result is NULL passes, so the name is tested for NULL first (R-004-1).
        var personalWithoutName = await SaveRefusedAsync(AccessTokenKind.Personal, name: null, runId: null);
        var personalWithRun = await SaveRefusedAsync(AccessTokenKind.Personal, "CI", run);
        var delegatedWithoutRun = await SaveRefusedAsync(AccessTokenKind.Delegated, name: null, runId: null);
        var delegatedWithName = await SaveRefusedAsync(AccessTokenKind.Delegated, "CI", run);
        var delegatedOfNoRun = await SaveRefusedAsync(AccessTokenKind.Delegated, name: null, Guid.NewGuid());

        foreach (var refused in new[] { personalWithoutName, personalWithRun, delegatedWithoutRun, delegatedWithName })
        {
            Assert.Equal((PostgresErrorCodes.CheckViolation, "CK_AccessTokens_KindFields"), refused);
        }

        Assert.Equal((PostgresErrorCodes.ForeignKeyViolation, "FK_AccessTokens_AiRuns_RunId"), delegatedOfNoRun);
    }

    private async Task<(string SqlState, string? Constraint)> SaveRefusedAsync(
        AccessTokenKind kind, string? name, Guid? runId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = _clock.GetUtcNow();
        database.AccessTokens.Add(new AccessToken
        {
            Id = Guid.CreateVersion7(now),
            UserId = _agent.Id,
            Kind = kind,
            Name = name,
            Hash = RandomNumberGenerator.GetBytes(32),
            Scopes = TicketsRead,
            RunId = runId,
            CreatedAt = now,
            ExpiresAt = now.AddHours(1),
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync(Token));
        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        return (postgres.SqlState, postgres.ConstraintName);
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string url, string bearer)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return client.SendAsync(request, Token);
    }

    /// <summary>The WWW-Authenticate header as the server wrote it.</summary>
    private static string Challenge(HttpResponseMessage response) =>
        response.Headers.NonValidated["WWW-Authenticate"].ToString();

    private static async Task<(HttpStatusCode Status, string? Account, string Body)> ReadAsync(
        HttpResponseMessage response) =>
        (response.StatusCode,
            response.Headers.TryGetValues("X-TicketFlow-Account", out var account) ? account.Single() : null,
            await response.Content.ReadAsStringAsync(Token));

    private async Task<JsonElement> JsonAsync(string token, string url) =>
        await Expect.StatusAsync(HttpStatusCode.OK, await GetAsync(_factory.CreateClient(), url, token));

    private async Task<Guid[]> IdsAsync(string token, string url) =>
        [
            .. (await JsonAsync(token, url)).GetProperty("items").EnumerateArray()
                .Select(ticket => ticket.GetProperty("id").GetGuid()),
        ];

    private async Task<bool> CanCommentAsync(string token) =>
        (await JsonAsync(token, $"/api/tickets/{_ticket}")).GetProperty("actions").GetProperty("comment").GetBoolean();

    private async Task<Guid> OpenTicketAsync(string subject)
    {
        var response = await _requester.SendAsync(
            HttpMethod.Post,
            "/api/tickets",
            new { title = $"{_mark} {subject}", description = "It fails.", categoryId = 2, priority = "Medium" });

        return (await Expect.StatusAsync(HttpStatusCode.Created, response)).GetProperty("id").GetGuid();
    }

    private async Task<CreatedAccessToken> DelegatedAsync(
        Person person, string[]? scopes = null, TimeSpan? lifetime = null)
    {
        // A delegated token belongs to a run: a finished one, so no dispatcher ever takes it.
        var run = await AiRunRows.SucceededAsync(_factory, person.Id, _ticket);
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AccessTokenService>().CreateDelegatedAsync(
            person.Id, run, scopes ?? TicketsRead, lifetime ?? TimeSpan.FromMinutes(15), Token);
    }

    private async Task<CreatedAccessToken> PersonalAsync(Person person, string name, TimeSpan? lifetime = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<AccessTokenService>().CreatePersonalAsync(
            person.Id, name, TicketsRead, lifetime ?? TimeSpan.FromDays(30), Token))!;
    }

    private static Task<HttpResponseMessage> CreateAsync(Person person, object body) =>
        person.SendAsync(HttpMethod.Post, "/api/access-tokens", body);

    private static Task<HttpResponseMessage> RevokeAsync(Person person, string url) =>
        person.SendAsync(HttpMethod.Delete, url, new { });

    private async Task<AccessToken> StoredAsync(Guid id)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessTokens
            .AsNoTracking()
            .SingleAsync(t => t.Id == id, Token);
    }

    private async Task ChangeRolesAsync(Person person, string? remove, string add)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByIdAsync(person.Id.ToString()))!;

        if (remove is not null)
        {
            Assert.True((await users.RemoveFromRoleAsync(user, remove)).Succeeded);
        }

        Assert.True((await users.AddToRoleAsync(user, add)).Succeeded);
    }

    private sealed class MovableClock(DateTimeOffset start) : TimeProvider
    {
        private long _ticks = start.UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }
}
