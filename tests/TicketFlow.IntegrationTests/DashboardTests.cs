using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

[CollectionDefinition(nameof(DashboardTests), DisableParallelization = true)]
public sealed class DashboardTestsCollection;

/// <summary>
/// Staff count every ticket in the shared database, so these tests run alone and compare what their
/// own tickets add.
/// </summary>
[Collection(nameof(DashboardTests))]
public sealed class DashboardTests : IAsyncDisposable
{
    // A stretch of the past that no other test writes resolutions in.
    private static readonly DateTimeOffset Now = new(2010, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString, clock: new FixedClock(Now));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task A_new_requester_sees_zeros_for_every_number_and_priority()
    {
        var requester = await SignInAsync(Roles.Requester);

        var summary = await SummaryAsync(requester);

        Assert.Equal((0, 0, 0, 0), Numbers(summary));
        Assert.Equal(
            [("Urgent", 0), ("High", 0), ("Medium", 0), ("Low", 0)],
            ByPriority(summary));
    }

    [Fact]
    public async Task Each_role_counts_what_it_can_see_and_matches_the_lists()
    {
        var ana = await SignInAsync(Roles.Requester);
        var bruno = await SignInAsync(Roles.Requester);
        var agent = await SignInAsync(Roles.SupportAgent);
        var admin = await SignInAsync(Roles.Administrator);
        var before = await SummaryAsync(admin);

        // Ana: open and unassigned (Urgent), open and assigned (Low), in progress, resolved.
        await OpenAsync(ana, "Urgent");
        var assigned = await OpenAsync(ana, "Low");
        await Expect.StatusAsync(HttpStatusCode.OK, await agent.AssignAsync(assigned, agent.Id));
        await StartAsync(agent, await OpenAsync(ana, "High"));
        await ResolveAsync(agent, await OpenAsync(ana, "Medium"));
        // Bruno: two open and unassigned.
        await OpenAsync(bruno, "Urgent");
        await OpenAsync(bruno, "Medium");

        var anas = await SummaryAsync(ana);
        var brunos = await SummaryAsync(bruno);
        var agents = await SummaryAsync(agent);
        var admins = await SummaryAsync(admin);

        Assert.Equal((2, 1, 1, 1), Numbers(anas));
        Assert.Equal([("Urgent", 1), ("High", 0), ("Medium", 0), ("Low", 1)], ByPriority(anas));
        Assert.Equal((2, 2, 0, 0), Numbers(brunos));
        Assert.Equal([("Urgent", 1), ("High", 0), ("Medium", 1), ("Low", 0)], ByPriority(brunos));

        // Both kinds of staff see everything: what was there plus what the two requesters added.
        foreach (var summary in new[] { agents, admins })
        {
            var (open, unassigned, inProgress, resolved) = Numbers(before);
            Assert.Equal((open + 4, unassigned + 3, inProgress + 1, resolved + 1), Numbers(summary));
            Assert.Equal(
                ByPriority(before).Zip([2, 0, 1, 1], (was, added) => (was.Priority, was.Count + added)),
                ByPriority(summary));
        }

        foreach (var person in new[] { ana, bruno, agent, admin })
        {
            await AssertMatchesListsAsync(person);
        }
    }

    [Fact]
    public async Task The_seven_days_include_their_first_instant_and_nothing_older()
    {
        var requester = await SignInAsync(Roles.Requester);
        var agent = await SignInAsync(Roles.SupportAgent);
        var onTheLimit = await OpenAsync(requester, "Medium");
        var justOlder = await OpenAsync(requester, "Medium");
        await ResolveAsync(agent, onTheLimit);
        await ResolveAsync(agent, justOlder);
        await ResolvedAtAsync(onTheLimit, Now.AddDays(-7));
        await ResolvedAtAsync(justOlder, Now.AddDays(-7).AddMicroseconds(-1));

        var summary = await SummaryAsync(requester);

        Assert.Equal(1, summary.GetProperty("resolvedLast7Days").GetInt32());
        Assert.Equal([onTheLimit], await ListedAsync(requester, "resolved=Last7Days"));
    }

    [Fact]
    public async Task Closing_keeps_a_resolution_while_reopening_and_direct_closing_do_not_count()
    {
        var requester = await SignInAsync(Roles.Requester);
        var agent = await SignInAsync(Roles.SupportAgent);
        var admin = await SignInAsync(Roles.Administrator);

        var closedAfterResolving = await OpenAsync(requester, "Medium");
        await ResolveAsync(agent, closedAfterResolving);
        await Expect.StatusAsync(
            HttpStatusCode.OK, await requester.StatusAsync(closedAfterResolving, TicketStatus.Closed));

        var reopened = await OpenAsync(requester, "Medium");
        await ResolveAsync(agent, reopened);
        await Expect.StatusAsync(
            HttpStatusCode.OK,
            await requester.StatusAsync(reopened, TicketStatus.InProgress, "It happened again."));

        var closedDirectly = await OpenAsync(requester, "Medium");
        await Expect.StatusAsync(
            HttpStatusCode.OK, await admin.StatusAsync(closedDirectly, TicketStatus.Closed, "Duplicate."));

        var summary = await SummaryAsync(requester);

        Assert.Equal((0, 0, 1, 1), Numbers(summary));
        Assert.Equal([closedAfterResolving], await ListedAsync(requester, "resolved=Last7Days"));
    }

    [Theory]
    [InlineData("resolved=Yesterday")]
    [InlineData("resolved=0")]
    [InlineData("resolved=true")]
    public async Task An_unknown_resolution_window_is_rejected(string query)
    {
        var requester = await SignInAsync(Roles.Requester);

        var response = await requester.Client.GetAsync($"/api/tickets?{query}", Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_summary_needs_a_session()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/dashboard/summary", Token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Every card and bar against the list it stands for.</summary>
    private static async Task AssertMatchesListsAsync(Person person)
    {
        var summary = await SummaryAsync(person);

        Assert.Equal(
            (
                await TotalAsync(person, "status=Open"),
                await TotalAsync(person, "status=Open&assignment=Unassigned"),
                await TotalAsync(person, "status=InProgress"),
                await TotalAsync(person, "resolved=Last7Days")),
            Numbers(summary));
        foreach (var (priority, count) in ByPriority(summary))
        {
            Assert.Equal(await TotalAsync(person, $"status=Open&priority={priority}"), count);
        }
    }

    // The database keeps microseconds, and the application never writes a date in the past.
    private static Task ResolvedAtAsync(Guid ticket, DateTimeOffset at) =>
        Sql.ExecuteAsync(
            $"""UPDATE "Tickets" SET "ResolvedAt" = '{at:yyyy-MM-dd HH:mm:ss.ffffff}+00' WHERE "Id" = '{ticket}'""");

    private async Task<Person> SignInAsync(string role) => await Person.SignInAsync(_factory, role, role);

    private static async Task<Guid> OpenAsync(Person requester, string priority)
    {
        var response = await requester.SendAsync(
            HttpMethod.Post,
            "/api/tickets",
            new { title = "Dashboard", description = "Invented.", categoryId = 2, priority });
        return (await Expect.StatusAsync(HttpStatusCode.Created, response)).GetProperty("id").GetGuid();
    }

    private static async Task StartAsync(Person agent, Guid ticket)
    {
        await Expect.StatusAsync(HttpStatusCode.OK, await agent.AssignAsync(ticket, agent.Id));
        await Expect.StatusAsync(HttpStatusCode.OK, await agent.StatusAsync(ticket, TicketStatus.InProgress));
    }

    private static async Task ResolveAsync(Person agent, Guid ticket)
    {
        await StartAsync(agent, ticket);
        await Expect.StatusAsync(
            HttpStatusCode.OK, await agent.StatusAsync(ticket, TicketStatus.Resolved, "Fixed."));
    }

    private static Task<JsonElement> SummaryAsync(Person person) =>
        person.Client.GetFromJsonAsync<JsonElement>("/api/dashboard/summary", Token);

    private static (int Open, int Unassigned, int InProgress, int Resolved) Numbers(JsonElement summary) => (
        summary.GetProperty("open").GetInt32(),
        summary.GetProperty("unassigned").GetInt32(),
        summary.GetProperty("inProgress").GetInt32(),
        summary.GetProperty("resolvedLast7Days").GetInt32());

    private static (string Priority, int Count)[] ByPriority(JsonElement summary) =>
    [
        .. summary.GetProperty("openByPriority").EnumerateArray()
            .Select(p => (p.GetProperty("priority").GetString()!, p.GetProperty("count").GetInt32())),
    ];

    private static async Task<int> TotalAsync(Person person, string query) =>
        (await person.Client.GetFromJsonAsync<JsonElement>($"/api/tickets?{query}", Token))
            .GetProperty("totalCount").GetInt32();

    private static async Task<Guid[]> ListedAsync(Person person, string query) =>
    [
        .. (await person.Client.GetFromJsonAsync<JsonElement>($"/api/tickets?{query}", Token))
            .GetProperty("items").EnumerateArray().Select(t => t.GetProperty("id").GetGuid()),
    ];
}
