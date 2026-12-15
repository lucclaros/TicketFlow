using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Auth;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

public sealed class TicketEndpointTests : IAsyncDisposable
{
    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task A_requester_creates_a_ticket_with_its_creation_entry()
    {
        var clock = new FixedClock(new DateTimeOffset(2001, 5, 6, 7, 8, 9, TimeSpan.Zero));
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, clock: clock);
        var requester = await SignInAsync(Roles.Requester, "Rita", factory);

        var response = await CreateAsync(requester, Body(title: "  Printer on fire  ", priority: "Urgent"));
        var created = await ReadAsync(response, HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        var ticket = await requester.GetFromJsonAsync<JsonElement>(response.Headers.Location, Token);
        var history = await requester.GetFromJsonAsync<JsonElement>($"/api/tickets/{id}/history", Token);

        Assert.Equal(created.GetRawText(), ticket.GetRawText());
        Assert.Equal("Printer on fire", ticket.GetProperty("title").GetString());
        Assert.Equal("Open", ticket.GetProperty("status").GetString());
        Assert.Equal("Urgent", ticket.GetProperty("priority").GetString());
        Assert.Equal("Software", ticket.GetProperty("category").GetProperty("name").GetString());
        Assert.Equal("Rita", ticket.GetProperty("requesterName").GetString());
        Assert.Equal(clock.GetUtcNow(), ticket.GetProperty("createdAt").GetDateTimeOffset());
        Assert.True(ticket.GetProperty("number").GetInt32() > 0);

        var entry = Assert.Single(history.EnumerateArray());
        Assert.Equal("Created", entry.GetProperty("eventType").GetString());
        Assert.Equal("Rita", entry.GetProperty("actorName").GetString());
        Assert.Equal(clock.GetUtcNow(), entry.GetProperty("occurredAt").GetDateTimeOffset());
        await using var scope = factory.Services.CreateAsyncScope();
        var stored = await Database(scope).Tickets.SingleAsync(t => t.Id == id, Token);
        Assert.Null(stored.AssigneeId);
    }

    [Fact]
    public async Task The_server_decides_the_requester_status_number_and_assignee()
    {
        var requester = await SignInAsync(Roles.Requester, "Rita");
        var body = Body();
        body["requesterId"] = Guid.NewGuid().ToString();
        body["assigneeId"] = Guid.NewGuid().ToString();
        body["status"] = "Closed";
        body["number"] = -5;
        body["createdAt"] = "1999-01-01T00:00:00Z";

        var created = await ReadAsync(await CreateAsync(requester, body), HttpStatusCode.Created);

        Assert.Equal("Open", created.GetProperty("status").GetString());
        Assert.Equal("Rita", created.GetProperty("requesterName").GetString());
        Assert.True(created.GetProperty("number").GetInt32() > 0);
        Assert.True(created.GetProperty("createdAt").GetDateTimeOffset().Year > 2000);
    }

    [Fact]
    public async Task Text_limits_apply_after_trimming()
    {
        var requester = await SignInAsync(Roles.Requester);
        var title = new string('t', Ticket.TitleMaxLength);
        var description = new string('d', Ticket.DescriptionMaxLength);

        var created = await ReadAsync(
            await CreateAsync(requester, Body($"  {title}  ", $"\n{description}\n")), HttpStatusCode.Created);

        Assert.Equal(title, created.GetProperty("title").GetString());
        Assert.Equal(description, created.GetProperty("description").GetString());
    }

    public static TheoryData<string, string?> InvalidFields => new()
    {
        { "title", null },
        { "title", "\"   \"" },
        { "title", $"\"{new string('a', Ticket.TitleMaxLength + 1)}\"" },
        { "title", "\"nul\\u0000\"" },
        { "description", null },
        { "description", "\" \\n \"" },
        { "description", $"\"{new string('a', Ticket.DescriptionMaxLength + 1)}\"" },
        { "categoryId", null },
        { "categoryId", "999999" },
        { "priority", null },
        { "priority", "\"Critical\"" },
        { "priority", "3" },
        { "priority", "\"3\"" },
    };

    [Theory]
    [MemberData(nameof(InvalidFields))]
    public async Task Invalid_data_is_rejected_and_nothing_is_saved(string field, string? json)
    {
        var requester = await SignInAsync(Roles.Requester);
        var body = Body();
        body[field] = json is null ? null : JsonNode.Parse(json);

        var response = await CreateAsync(requester, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await TotalCountAsync(requester));
    }

    [Fact]
    public async Task Inactive_categories_are_not_listed_and_cannot_be_used()
    {
        var requester = await SignInAsync(Roles.Requester);
        await using var scope = _factory.Services.CreateAsyncScope();
        var database = Database(scope);
        var retired = new Category { Name = $"Retired {Guid.NewGuid():N}", IsActive = false };
        database.Categories.Add(retired);
        await database.SaveChangesAsync(Token);

        try
        {
            var catalog = await requester.GetFromJsonAsync<JsonElement>("/api/categories", Token);
            var response = await CreateAsync(requester, Body(categoryId: retired.Id));
            var problem = await ReadAsync(response, HttpStatusCode.BadRequest);

            var names = catalog.EnumerateArray().Select(c => c.GetProperty("name").GetString()).ToArray();
            Assert.Equal(["Access and accounts", "Hardware", "Network", "Other", "Software"], names);
            Assert.True(problem.GetProperty("errors").TryGetProperty("CategoryId", out _));
        }
        finally
        {
            database.Categories.Remove(retired);
            await database.SaveChangesAsync(Token);
        }
    }

    [Theory]
    [InlineData(Roles.SupportAgent)]
    [InlineData(Roles.Administrator)]
    public async Task Support_staff_cannot_create_tickets(string role)
    {
        var staff = await SignInAsync(role);
        var title = $"staff-{Guid.NewGuid():N}";

        var response = await CreateAsync(staff, Body(title));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await using var scope = _factory.Services.CreateAsyncScope();
        Assert.False(await Database(scope).Tickets.AnyAsync(t => t.Title == title, Token));
    }

    [Theory]
    [InlineData("/api/categories")]
    [InlineData("/api/tickets")]
    [InlineData("/api/tickets/0199b1a0-0000-7000-8000-00000000dead")]
    [InlineData("/api/tickets/0199b1a0-0000-7000-8000-00000000dead/history")]
    public async Task Reading_requires_a_session(string url)
    {
        using var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(url, Token)).StatusCode);
    }

    [Fact]
    public async Task Creating_requires_a_session_and_an_antiforgery_token()
    {
        using var anonymous = _factory.CreateClient();
        var requester = await SignInAsync(Roles.Requester);

        var withoutSession = await CreateAsync(anonymous, Body());
        var withoutToken = await requester.PostWithTokenAsync("/api/tickets", null, Body());

        Assert.Equal(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        Assert.Equal(0, await TotalCountAsync(requester));
    }

    [Fact]
    public async Task A_ticket_is_not_saved_when_its_history_cannot_be_written()
    {
        // The trigger only fails entries of this test's tickets, so other tests are unaffected.
        await ExecuteSqlAsync(
            """
            CREATE OR REPLACE FUNCTION fail_ticket_history() RETURNS trigger AS $$
            BEGIN
              IF EXISTS (SELECT 1 FROM "Tickets" WHERE "Id" = NEW."TicketId" AND "Title" LIKE 'rollback-%') THEN
                RAISE EXCEPTION 'forced history failure';
              END IF;
              RETURN NEW;
            END $$ LANGUAGE plpgsql;
            CREATE OR REPLACE TRIGGER fail_ticket_history BEFORE INSERT ON "TicketHistory"
              FOR EACH ROW EXECUTE FUNCTION fail_ticket_history();
            """);
        var requester = await SignInAsync(Roles.Requester);

        try
        {
            var response = await CreateAsync(requester, Body($"rollback-{Guid.NewGuid():N}"));

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(0, await TotalCountAsync(requester));
        }
        finally
        {
            await ExecuteSqlAsync("""DROP TRIGGER IF EXISTS fail_ticket_history ON "TicketHistory";""");
        }
    }

    [Fact]
    public async Task Requesters_only_see_their_own_tickets()
    {
        var ana = await SignInAsync(Roles.Requester, "Ana");
        var bea = await SignInAsync(Roles.Requester, "Bea");
        var anaTicket = await CreateTicketAsync(ana);
        var beaTicket = await CreateTicketAsync(bea);

        foreach (var (client, own, foreign) in new[] { (ana, anaTicket, beaTicket), (bea, beaTicket, anaTicket) })
        {
            var page = await client.GetFromJsonAsync<JsonElement>("/api/tickets", Token);
            Assert.Equal(1, page.GetProperty("totalCount").GetInt32());
            Assert.Equal(own, Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("id").GetGuid());

            var next = await client.GetFromJsonAsync<JsonElement>("/api/tickets?page=2&pageSize=1", Token);
            Assert.Equal(1, next.GetProperty("totalCount").GetInt32());
            Assert.Empty(next.GetProperty("items").EnumerateArray());

            foreach (var suffix in new[] { "", "/history" })
            {
                var theirs = await NotFoundAsync(client, $"/api/tickets/{foreign}{suffix}");
                var missing = await NotFoundAsync(client, $"/api/tickets/{Guid.NewGuid()}{suffix}");
                Assert.Equal(missing, theirs);
            }
        }
    }

    [Theory]
    [InlineData(Roles.SupportAgent)]
    [InlineData(Roles.Administrator)]
    public async Task Support_staff_see_every_ticket(string role)
    {
        var first = await CreateTicketAsync(await SignInAsync(Roles.Requester, "Ana"));
        var second = await CreateTicketAsync(await SignInAsync(Roles.Requester, "Bea"));
        var staff = await SignInAsync(role);

        var page = await staff.GetFromJsonAsync<JsonElement>("/api/tickets?pageSize=100", Token);

        var ids = page.GetProperty("items").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToArray();
        Assert.Contains(first, ids);
        Assert.Contains(second, ids);
        foreach (var id in new[] { first, second })
        {
            Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"/api/tickets/{id}", Token)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync($"/api/tickets/{id}/history", Token)).StatusCode);
        }
    }

    [Fact]
    public async Task Pages_are_stable_when_tickets_share_the_same_moment()
    {
        var clock = new FixedClock(new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, clock: clock);
        var requester = await SignInAsync(Roles.Requester, factory: factory);
        var created = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            created.Add(await CreateTicketAsync(requester));
        }

        var seen = new List<Guid>();
        for (var page = 1; page <= 3; page++)
        {
            var result = await requester.GetFromJsonAsync<JsonElement>($"/api/tickets?page={page}&pageSize=2", Token);
            Assert.Equal(5, result.GetProperty("totalCount").GetInt32());
            seen.AddRange(result.GetProperty("items").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()));
        }

        // Newest first, then by id: PostgreSQL orders uuids like their text form.
        Assert.Equal(created.OrderByDescending(id => id.ToString(), StringComparer.Ordinal), seen);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=1000001")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=101")]
    [InlineData("pageSize=abc")]
    public async Task Paging_outside_the_allowed_range_is_rejected(string query)
    {
        var requester = await SignInAsync(Roles.Requester);

        var response = await requester.GetAsync($"/api/tickets?{query}", Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Responses_expose_only_the_documented_fields_and_name_the_account()
    {
        var requester = await SignInAsync(Roles.Requester);
        var id = await CreateTicketAsync(requester);
        var me = await requester.GetFromJsonAsync<SessionResponse>("/api/auth/me", Token);

        var response = await requester.GetAsync("/api/tickets", Token);
        var page = await ReadAsync(response, HttpStatusCode.OK);
        var ticket = await requester.GetFromJsonAsync<JsonElement>($"/api/tickets/{id}", Token);
        var history = await requester.GetFromJsonAsync<JsonElement>($"/api/tickets/{id}/history", Token);

        Assert.Equal(20, page.GetProperty("pageSize").GetInt32());
        Assert.Equal(
            "id number title status priority categoryName requesterName assigneeName createdAt updatedAt",
            Fields(page.GetProperty("items")[0]));
        Assert.Equal(
            "id number title description status priority category requesterName assigneeName assigneeId "
            + "createdAt updatedAt version actions",
            Fields(ticket));
        Assert.Equal("id eventType actorName oldValue newValue commentId comment occurredAt", Fields(history[0]));
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(me!.Id.ToString(), Assert.Single(response.Headers.GetValues("X-TicketFlow-Account")));

        static string Fields(JsonElement element) =>
            string.Join(' ', element.EnumerateObject().Select(p => p.Name));
    }

    [Theory]
    [InlineData("""INSERT INTO "Categories" ("Name", "IsActive") VALUES ('HARDWARE', true)""", "IX_Categories_Name")]
    [InlineData("""INSERT INTO "Categories" ("Name", "IsActive") VALUES ('  ', true)""", "CK_Categories_Name")]
    [InlineData("""UPDATE "Tickets" SET "Title" = ' ' WHERE "Id" = '{0}'""", "CK_Tickets_Title")]
    [InlineData("""UPDATE "Tickets" SET "Status" = 9 WHERE "Id" = '{0}'""", "CK_Tickets_Status")]
    [InlineData("""UPDATE "Tickets" SET "Priority" = 0 WHERE "Id" = '{0}'""", "CK_Tickets_Priority")]
    [InlineData("""UPDATE "Tickets" SET "CategoryId" = 999999 WHERE "Id" = '{0}'""", "FK_Tickets_Categories_CategoryId")]
    [InlineData("""DELETE FROM "Tickets" WHERE "Id" = '{0}'""", "FK_TicketHistory_Tickets_TicketId")]
    public async Task The_database_enforces_its_own_rules(string sql, string constraint)
    {
        var id = await CreateTicketAsync(await SignInAsync(Roles.Requester));

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => ExecuteSqlAsync(sql.Replace("{0}", id.ToString())));

        Assert.Equal(constraint, exception.ConstraintName);
    }

    [Fact]
    public async Task OpenApi_documents_the_ticket_contracts()
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, "Development");
        using var client = factory.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Token);

        var paths = document.GetProperty("paths");
        var create = paths.GetProperty("/api/tickets").GetProperty("post");
        Assert.Contains("X-XSRF-TOKEN", create.GetProperty("parameters").ToString());
        Assert.Equal(["201", "400", "401", "403"], Codes(create));
        Assert.Equal(["200", "400", "401"], Codes(paths.GetProperty("/api/tickets").GetProperty("get")));
        Assert.Equal(["200", "401", "404"], Codes(paths.GetProperty("/api/tickets/{id}").GetProperty("get")));
        Assert.Equal(["200", "401", "404"], Codes(paths.GetProperty("/api/tickets/{id}/history").GetProperty("get")));
        Assert.Equal(["200", "401"], Codes(paths.GetProperty("/api/categories").GetProperty("get")));
        foreach (var (path, method) in new[]
        {
            ("/api/tickets/{id}/assignee", "put"),
            ("/api/tickets/{id}/classification", "put"),
            ("/api/tickets/{id}/status", "post"),
        })
        {
            var operation = paths.GetProperty(path).GetProperty(method);
            Assert.Equal(["200", "400", "401", "403", "404", "409"], Codes(operation));
            Assert.Contains("X-XSRF-TOKEN", operation.GetProperty("parameters").ToString());
        }

        Assert.Equal(["200", "401", "403"], Codes(paths.GetProperty("/api/agents").GetProperty("get")));
        var comments = paths.GetProperty("/api/tickets/{id}/comments");
        Assert.Equal(["200", "401", "404"], Codes(comments.GetProperty("get")));
        Assert.Equal(["201", "400", "401", "403", "404", "409"], Codes(comments.GetProperty("post")));
        Assert.Contains("X-XSRF-TOKEN", comments.GetProperty("post").GetProperty("parameters").ToString());
        var query = paths.GetProperty("/api/tickets").GetProperty("get").GetProperty("parameters")
            .EnumerateArray()
            .ToDictionary(p => p.GetProperty("name").GetString()!, p => p.GetProperty("schema"));
        Assert.Equal(
            [
                "assignment", "categoryId", "direction", "page", "pageSize", "priority", "resolved", "search", "sort",
                "status",
            ],
            query.Keys.Order());
        Assert.Equal(["All", "Mine", "Unassigned"], Values("assignment"));
        Assert.Equal(["Updated", "Created", "Priority", "Number"], Values("sort"));
        Assert.Equal(["Desc", "Asc"], Values("direction"));
        Assert.Contains("WaitingForRequester", Values("status"));
        Assert.Contains("Urgent", Values("priority"));

        Assert.Equal(["Last7Days"], Values("resolved"));
        var summary = paths.GetProperty("/api/dashboard/summary").GetProperty("get");
        Assert.Equal(["200", "401"], Codes(summary));

        var schemas = document.GetProperty("components").GetProperty("schemas").ToString();
        Assert.Contains("\"Urgent\"", schemas);
        Assert.Contains("\"WaitingForRequester\"", schemas);

        string[] Values(string name) => [.. query[name].GetProperty("enum").EnumerateArray().Select(v => v.GetString()!)];

        static string[] Codes(JsonElement operation) =>
            [.. operation.GetProperty("responses").EnumerateObject().Select(r => r.Name).Order()];
    }

    private static JsonObject Body(
        string title = "Cannot open the report",
        string description = "It fails with an error.",
        int categoryId = 2,
        string priority = "Medium") => new()
        {
            ["title"] = title,
            ["description"] = description,
            ["categoryId"] = categoryId,
            ["priority"] = priority,
        };

    private static AppDbContext Database(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<AppDbContext>();

    /// <summary>A client with its own cookies, signed in with a new account.</summary>
    private async Task<HttpClient> SignInAsync(string role, string name = "Test User", ApiFactory? factory = null)
    {
        factory ??= _factory;
        var email = AuthClient.NewEmail("ticket");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<AccountService>();
            Assert.True((await accounts.CreateAsync(email, name, AuthClient.Password, role, Token)).Succeeded);
        }

        var client = factory.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await client.LoginAsync(email)).StatusCode);
        return client;
    }

    private static async Task<HttpResponseMessage> CreateAsync(HttpClient client, JsonObject body) =>
        await client.PostWithTokenAsync("/api/tickets", await client.GetAntiforgeryTokenAsync(), body);

    private static async Task<Guid> CreateTicketAsync(HttpClient client) =>
        (await ReadAsync(await CreateAsync(client, Body()), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Token);
    }

    private static async Task<int> TotalCountAsync(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/tickets", Token)).GetProperty("totalCount").GetInt32();

    /// <summary>The body of a 404 without its per-request trace id.</summary>
    private static async Task<string> NotFoundAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url, Token);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = (await response.Content.ReadFromJsonAsync<JsonObject>(Token))!;
        problem.Remove("traceId");
        return problem.ToJsonString();
    }

    private static async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Token);
    }
}
