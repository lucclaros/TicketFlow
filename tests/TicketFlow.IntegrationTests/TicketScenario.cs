using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketFlow.Api.Features.Auth;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>A signed-in user with their own cookies.</summary>
internal sealed record Person(HttpClient Client, Guid Id, string Name)
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static async Task<Person> SignInAsync(ApiFactory factory, string role, string name)
    {
        var email = AuthClient.NewEmail("person");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<AccountService>();
            Assert.True((await accounts.CreateAsync(email, name, AuthClient.Password, role, Token)).Succeeded);
        }

        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email)).StatusCode);
        var me = await client.GetFromJsonAsync<SessionResponse>("/api/auth/me", Token);
        return new Person(client, me!.Id, name);
    }

    public async Task<Guid> OpenTicketAsync()
    {
        var response = await SendAsync(
            HttpMethod.Post,
            "/api/tickets",
            new { title = "Cannot sign in", description = "It fails.", categoryId = 2, priority = "Medium" });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("id").GetGuid();
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object body)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-XSRF-TOKEN", await Client.GetAntiforgeryTokenAsync());
        return await Client.SendAsync(request, Token);
    }

    public Task<JsonElement> TicketAsync(Guid id) =>
        Client.GetFromJsonAsync<JsonElement>($"/api/tickets/{id}", Token);

    public async Task<uint> VersionAsync(Guid id) => (await TicketAsync(id)).GetProperty("version").GetUInt32();

    public async Task<JsonElement[]> HistoryAsync(Guid id) =>
        [.. (await Client.GetFromJsonAsync<JsonElement>($"/api/tickets/{id}/history", Token)).EnumerateArray()];

    public async Task<HttpResponseMessage> AssignAsync(Guid id, Guid? assigneeId, uint? version = null) =>
        await SendAsync(
            HttpMethod.Put,
            $"/api/tickets/{id}/assignee",
            new { assigneeId, version = version ?? await VersionAsync(id) });

    public async Task<HttpResponseMessage> ClassifyAsync(
        Guid id, int categoryId, string priority, uint? version = null) =>
        await SendAsync(
            HttpMethod.Put,
            $"/api/tickets/{id}/classification",
            new { categoryId, priority, version = version ?? await VersionAsync(id) });

    public async Task<HttpResponseMessage> StatusAsync(
        Guid id, TicketStatus status, string? comment = null, uint? version = null) =>
        await SendAsync(
            HttpMethod.Post,
            $"/api/tickets/{id}/status",
            new { status = status.ToString(), comment, version = version ?? await VersionAsync(id) });

    public async Task<HttpResponseMessage> CommentAsync(Guid id, string body, uint? version = null) =>
        await SendAsync(
            HttpMethod.Post,
            $"/api/tickets/{id}/comments",
            new { body, version = version ?? await VersionAsync(id) });

    public async Task<JsonElement[]> CommentsAsync(Guid id) =>
        [.. (await Client.GetFromJsonAsync<JsonElement>($"/api/tickets/{id}/comments", Token)).EnumerateArray()];
}

/// <summary>Makes two writes to the same ticket really collide.</summary>
internal static class Race
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// Holds a lock on the ticket row, so both requests read the same version before either can write.
    /// </summary>
    public static async Task<HttpResponseMessage[]> OnTicketAsync(
        Guid ticketId, Func<Task<HttpResponseMessage>> first, Func<Task<HttpResponseMessage>> second)
    {
        await using var blocker = new NpgsqlConnection(TestDatabase.ConnectionString);
        await blocker.OpenAsync(Token);
        await using var transaction = await blocker.BeginTransactionAsync(Token);
        await using (var hold = new NpgsqlCommand(
            $"""SELECT 1 FROM "Tickets" WHERE "Id" = '{ticketId}' FOR UPDATE""", blocker, transaction))
        {
            await hold.ExecuteNonQueryAsync(Token);
        }

        var requests = new[] { first(), second() };
        await WaitForBlockedWritersAsync(requests.Length);
        await transaction.CommitAsync(Token);
        return await Task.WhenAll(requests);
    }

    private static async Task WaitForBlockedWritersAsync(int count)
    {
        await using var observer = new NpgsqlConnection(TestDatabase.ConnectionString);
        await observer.OpenAsync(Token);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*) FROM pg_stat_activity
            WHERE datname = current_database() AND wait_event_type = 'Lock'
              AND query LIKE '%Ticket%' AND query NOT LIKE '%TRIGGER%'
            """,
            observer);

        for (var attempt = 0; attempt < 100; attempt++)
        {
            if ((long)(await command.ExecuteScalarAsync(Token))! >= count)
            {
                return;
            }

            await Task.Delay(50, Token);
        }

        Assert.Fail("The two writes never ran into each other.");
    }
}

internal static class Expect
{
    public static async Task<JsonElement> StatusAsync(HttpStatusCode expected, HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement;
    }

    public static async Task ProblemAsync(HttpStatusCode expected, string code, HttpResponseMessage response) =>
        Assert.Equal(code, (await StatusAsync(expected, response)).GetProperty("code").GetString());
}

internal static class Sql
{
    public static async Task ExecuteAsync(string sql)
    {
        var token = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(token);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(token);
    }
}

internal static class Rows
{
    /// <summary>Counts the rows of every table whose values contain the text.</summary>
    public static async Task<long> ContainingAsync(string text)
    {
        var token = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(token);

        var tables = new List<string>();
        await using (var list = new NpgsqlCommand(
            """
            SELECT format('%I.%I', table_schema, table_name) FROM information_schema.tables
            WHERE table_type = 'BASE TABLE' AND table_schema NOT IN ('pg_catalog', 'information_schema')
            """,
            connection))
        await using (var reader = await list.ExecuteReaderAsync(token))
        {
            while (await reader.ReadAsync(token))
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.Contains("public.\"AccessTokens\"", tables);

        long found = 0;
        foreach (var table in tables)
        {
            await using var search = new NpgsqlCommand(
                $"SELECT count(*) FROM {table} AS t WHERE strpos(row_to_json(t)::text, $1) > 0", connection);
            search.Parameters.Add(new NpgsqlParameter { Value = text });
            found += (long)(await search.ExecuteScalarAsync(token))!;
        }

        return found;
    }
}

internal sealed class FixedClock(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}
