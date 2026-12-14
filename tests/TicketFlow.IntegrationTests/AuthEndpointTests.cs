using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Auth;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

public sealed class AuthEndpointTests : IAsyncDisposable
{
    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Registration_always_creates_a_requester_even_when_the_body_asks_for_a_role()
    {
        using var client = _factory.CreateClient();
        var email = AuthClient.NewEmail();

        var response = await client.PostWithTokenAsync(
            "/api/auth/register",
            await client.GetAntiforgeryTokenAsync(),
            new
            {
                email,
                displayName = "Sneaky",
                password = AuthClient.Password,
                role = Roles.Administrator,
                roles = new[] { Roles.SupportAgent },
            });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await client.LoginAsync(email);
        var session = await client.GetFromJsonAsync<SessionResponse>("/api/auth/me", Token);
        Assert.Equal(Roles.Requester, session!.Role);
        Assert.Equal([Roles.Requester], await GetRolesAsync(email));
    }

    [Theory]
    [InlineData("o'brien")]
    [InlineData("josé.pérez")]
    public async Task Registration_accepts_valid_email_addresses_with_uncommon_characters(string localPart)
    {
        using var client = _factory.CreateClient();
        var email = AuthClient.NewEmail(localPart);

        var response = await client.RegisterAsync(email);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email)).StatusCode);
        var me = await client.GetAsync("/api/auth/me", Token);
        Assert.True(me.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Registration_does_not_sign_the_user_in()
    {
        using var client = _factory.CreateClient();

        await client.RegisterAsync(AuthClient.NewEmail());

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Token)).StatusCode);
    }

    [Fact]
    public async Task Registration_rejects_a_duplicate_email_and_a_short_password()
    {
        using var client = _factory.CreateClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);

        var duplicate = await client.RegisterAsync(email.ToUpperInvariant());
        var weak = await client.PostWithTokenAsync(
            "/api/auth/register",
            await client.GetAntiforgeryTokenAsync(),
            new RegisterRequest(AuthClient.NewEmail(), "Name", "short"));

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        var problem = await weak.Content.ReadFromJsonAsync<ValidationProblemDetails>(Token);
        Assert.Contains("Password", problem!.Errors.Keys);
    }

    [Fact]
    public async Task Registration_is_rolled_back_when_the_role_cannot_be_assigned()
    {
        // The trigger only fails role assignments for this test's emails, so other tests are unaffected.
        await ExecuteSqlAsync(
            """
            CREATE OR REPLACE FUNCTION fail_role_assignment() RETURNS trigger AS $$
            BEGIN
              IF EXISTS (SELECT 1 FROM "AspNetUsers" WHERE "Id" = NEW."UserId" AND "Email" LIKE 'rollback-%') THEN
                RAISE EXCEPTION 'forced role assignment failure';
              END IF;
              RETURN NEW;
            END $$ LANGUAGE plpgsql;
            CREATE OR REPLACE TRIGGER fail_role_assignment BEFORE INSERT ON "AspNetUserRoles"
              FOR EACH ROW EXECUTE FUNCTION fail_role_assignment();
            """);
        using var client = _factory.CreateClient();
        var email = AuthClient.NewEmail("rollback");

        try
        {
            var response = await client.RegisterAsync(email);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            await using var scope = _factory.Services.CreateAsyncScope();
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await users.FindByEmailAsync(email));
        }
        finally
        {
            await ExecuteSqlAsync("""DROP TRIGGER IF EXISTS fail_role_assignment ON "AspNetUserRoles";""");
        }
    }

    [Theory]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("POST", "/api/auth/logout")]
    public async Task Protected_endpoints_answer_401_without_a_session(string method, string url)
    {
        using var client = _factory.CreateClient(new() { AllowAutoRedirect = false });

        var response = method == "GET"
            ? await client.GetAsync(url, Token)
            : await client.PostWithTokenAsync(url, await client.GetAntiforgeryTokenAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-valid-token")]
    public async Task Writes_without_a_valid_antiforgery_token_are_rejected(string? token)
    {
        using var client = _factory.CreateClient();
        var existing = AuthClient.NewEmail();
        await client.RegisterAsync(existing);
        var rejected = AuthClient.NewEmail();

        var register = await client.PostWithTokenAsync(
            "/api/auth/register", token, new RegisterRequest(rejected, "Name", AuthClient.Password));
        var login = await client.PostWithTokenAsync(
            "/api/auth/login", token, new LoginRequest(existing, AuthClient.Password));
        await client.LoginAsync(existing);
        var logout = await client.PostWithTokenAsync("/api/auth/logout", token);

        Assert.Equal(HttpStatusCode.BadRequest, register.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, login.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, logout.StatusCode);
        Assert.Contains("antiforgery_failed", await logout.Content.ReadAsStringAsync(Token));
        // Nothing happened: the account was not created and the session is still open.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.LoginAsync(rejected)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Token)).StatusCode);
    }

    [Fact]
    public async Task A_token_issued_before_signing_in_is_not_accepted_afterwards()
    {
        using var client = _factory.CreateClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);
        var anonymousToken = await client.GetAntiforgeryTokenAsync();
        await client.PostWithTokenAsync(
            "/api/auth/login", anonymousToken, new LoginRequest(email, AuthClient.Password));

        var response = await client.PostWithTokenAsync("/api/auth/logout", anonymousToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_antiforgery_response_names_the_account_its_token_belongs_to()
    {
        using var client = _factory.CreateClient();
        var first = AuthClient.NewEmail("first");
        var second = AuthClient.NewEmail("second");
        await client.RegisterAsync(first);
        await client.RegisterAsync(second);

        var anonymous = await client.GetFromJsonAsync<AntiforgeryResponse>("/api/auth/antiforgery", Token);
        await client.LoginAsync(first);
        var response = await client.GetAsync("/api/auth/antiforgery", Token);
        var signedIn = await response.Content.ReadFromJsonAsync<AntiforgeryResponse>(Token);
        await client.LoginAsync(second);
        var withFirstToken = await client.PostWithTokenAsync("/api/auth/logout", signedIn!.Token);

        Assert.Null(anonymous!.User);
        Assert.Equal(first, signedIn.User!.Email);
        Assert.Equal(Roles.Requester, signedIn.User.Role);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(HttpStatusCode.BadRequest, withFirstToken.StatusCode);
        var current = await client.GetFromJsonAsync<SessionResponse>("/api/auth/me", Token);
        Assert.Equal(second, current!.Email);
    }

    [Fact]
    public async Task A_session_of_a_deleted_account_gets_an_anonymous_token()
    {
        using var client = _factory.CreateClient();
        var email = AuthClient.NewEmail("deleted");
        await client.RegisterAsync(email);
        await client.LoginAsync(email);
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.DeleteAsync((await users.FindByEmailAsync(email))!)).Succeeded);
        }

        var session = await client.GetFromJsonAsync<AntiforgeryResponse>("/api/auth/antiforgery", Token);
        var next = AuthClient.NewEmail();
        var register = await client.PostWithTokenAsync(
            "/api/auth/register", session!.Token, new RegisterRequest(next, "Name", AuthClient.Password));

        Assert.Null(session.User);
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Token)).StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        using var client = _factory.CreateClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Token)).StatusCode);

        var logout = await client.PostWithTokenAsync(
            "/api/auth/logout", await client.GetAntiforgeryTokenAsync());

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/auth/me", Token)).StatusCode);
    }

    [Fact]
    public async Task Five_failed_attempts_lock_the_account()
    {
        using var client = _factory.CreateClient();
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var failed = await client.LoginAsync(email, "wrong password");
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
        }

        var withCorrectPassword = await client.LoginAsync(email);

        Assert.Equal(HttpStatusCode.Unauthorized, withCorrectPassword.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.True(await users.IsLockedOutAsync((await users.FindByEmailAsync(email))!));
    }

    [Fact]
    public async Task Sign_in_is_rate_limited()
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, authenticationPermitsPerMinute: 2);
        using var client = factory.CreateClient();

        await client.LoginAsync(AuthClient.NewEmail());
        await client.LoginAsync(AuthClient.NewEmail());
        var limited = await client.LoginAsync(AuthClient.NewEmail());

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Fact]
    public async Task Registration_is_rate_limited()
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, authenticationPermitsPerMinute: 2);
        using var client = factory.CreateClient();
        var rejected = AuthClient.NewEmail();

        Assert.Equal(HttpStatusCode.Created, (await client.RegisterAsync(AuthClient.NewEmail())).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.RegisterAsync(AuthClient.NewEmail())).StatusCode);
        var limited = await client.RegisterAsync(rejected);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await users.FindByEmailAsync(rejected));
    }

    [Fact]
    public async Task Outside_local_environments_cookies_require_https()
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, "Production");
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var email = AuthClient.NewEmail();
        await client.RegisterAsync(email);

        var login = await client.LoginAsync(email);

        var cookie = Assert.Single(
            login.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("__Host-TicketFlow.Session=", StringComparison.Ordinal));
        Assert.Contains("secure", cookie);
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=lax", cookie);
        Assert.Contains("path=/", cookie);
    }

    [Fact]
    public async Task OpenApi_describes_the_authentication_contract()
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, "Development");
        using var client = factory.CreateClient();

        var document = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/openapi/v1.json", Token);

        var paths = document.GetProperty("paths");
        foreach (var path in new[] { "antiforgery", "register", "login", "logout", "me" })
        {
            Assert.True(paths.TryGetProperty($"/api/auth/{path}", out _), path);
        }

        var login = paths.GetProperty("/api/auth/login").GetProperty("post");
        Assert.Contains("X-XSRF-TOKEN", login.GetProperty("parameters").ToString());
        Assert.True(login.GetProperty("responses").TryGetProperty("429", out _));
        Assert.DoesNotContain("role", document.GetProperty("components").GetProperty("schemas")
            .GetProperty("RegisterRequest").ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private async Task<IList<string>> GetRolesAsync(string email)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return await users.GetRolesAsync((await users.FindByEmailAsync(email))!);
    }

    private static async Task ExecuteSqlAsync(string sql)
    {
        await using var dataSource = NpgsqlDataSource.Create(TestDatabase.ConnectionString);
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Token);
    }
}
