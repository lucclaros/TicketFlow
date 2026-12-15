using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The test database is shared, so every test marks its titles and searches for the mark: staff see
/// the tickets of all tests.
/// </summary>
public sealed class TicketListTests : IAsyncDisposable
{
    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString);
    private readonly string _mark = Guid.NewGuid().ToString("N");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _factory.DisposeAsync();

    [Fact]
    public async Task Filters_apply_together()
    {
        var requester = await SignInAsync(Roles.Requester);
        var admin = await SignInAsync(Roles.Administrator);
        var wanted = await OpenAsync(requester, "wanted", categoryId: 3, priority: "High");
        await OpenAsync(requester, "other category", categoryId: 2, priority: "High");
        await OpenAsync(requester, "other priority", categoryId: 3, priority: "Low");
        var closed = await OpenAsync(requester, "other status", categoryId: 3, priority: "High");
        await Expect.StatusAsync(HttpStatusCode.OK, await admin.StatusAsync(closed.Id, TicketStatus.Closed, "Duplicate"));

        var page = await ListAsync(admin, $"search={_mark}&status=Open&priority=High&categoryId=3&assignment=Unassigned");
        var lowerCase = await ListAsync(admin, $"search={_mark}&status=open&priority=high&categoryId=3");

        Assert.Equal([wanted.Id], page.Ids);
        Assert.Equal(1, page.TotalCount);
        Assert.Equal([wanted.Id], lowerCase.Ids);
    }

    [Fact]
    public async Task A_number_is_found_exactly_with_or_without_the_hash()
    {
        var requester = await SignInAsync(Roles.Requester);
        var admin = await SignInAsync(Roles.Administrator);
        var first = await OpenAsync(requester, "first");
        await OpenAsync(requester, "second");

        var withHash = await ListAsync(admin, $"search=%23{first.Number}");
        var bare = await ListAsync(requester, $"search=%20{first.Number}%20");
        var longer = await ListAsync(requester, $"search=%23{first.Number}0");
        var tooBig = await ListAsync(requester, "search=%2399999999999");

        Assert.Equal([first.Id], withHash.Ids);
        // The bare digits also search titles, and the mark may contain them.
        Assert.Contains(first.Id, bare.Ids);
        Assert.Empty(longer.Ids);
        Assert.Empty(tooBig.Ids);
    }

    [Fact]
    public async Task A_title_is_searched_by_any_part_ignoring_case()
    {
        var requester = await SignInAsync(Roles.Requester);
        var ticket = await OpenAsync(requester, "Printer on FIRE");

        var page = await ListAsync(requester, $"search={Uri.EscapeDataString($"{_mark.ToUpperInvariant()} printer ON fi")}");

        Assert.Equal([ticket.Id], page.Ids);
    }

    [Theory]
    [InlineData("100%", "100x")]
    [InlineData("a_b", "axb")]
    [InlineData(@"c:\drive", "c:drive")]
    [InlineData("it's", "its")]
    public async Task Special_characters_are_searched_as_text(string literal, string decoy)
    {
        var requester = await SignInAsync(Roles.Requester);
        var ticket = await OpenAsync(requester, literal);
        await OpenAsync(requester, decoy);

        var page = await ListAsync(requester, $"search={Uri.EscapeDataString($"{_mark} {literal}")}");

        Assert.Equal([ticket.Id], page.Ids);
    }

    [Fact]
    public async Task Totals_count_what_each_role_can_see_before_paging()
    {
        var ana = await SignInAsync(Roles.Requester);
        var bruno = await SignInAsync(Roles.Requester);
        var agent = await SignInAsync(Roles.SupportAgent);
        var admin = await SignInAsync(Roles.Administrator);
        for (var i = 0; i < 3; i++)
        {
            await OpenAsync(ana, $"ana {i}");
        }

        await OpenAsync(bruno, "bruno");

        foreach (var (person, expected) in new[] { (ana, 3), (bruno, 1), (agent, 4), (admin, 4) })
        {
            var page = await ListAsync(person, $"search={_mark}&pageSize=2");
            Assert.Equal(expected, page.TotalCount);
            Assert.Equal(Math.Min(2, expected), page.Ids.Length);
        }

        var beyond = await ListAsync(ana, $"search={_mark}&pageSize=2&page=9");
        Assert.Empty(beyond.Ids);
        Assert.Equal(3, beyond.TotalCount);
    }

    [Fact]
    public async Task Mine_is_whoever_is_signed_in_and_unassigned_has_no_one()
    {
        var requester = await SignInAsync(Roles.Requester);
        var agent = await SignInAsync(Roles.SupportAgent);
        var colleague = await SignInAsync(Roles.SupportAgent);
        var mine = await OpenAsync(requester, "mine");
        var theirs = await OpenAsync(requester, "theirs");
        var free = await OpenAsync(requester, "free");
        await Expect.StatusAsync(HttpStatusCode.OK, await agent.AssignAsync(mine.Id, agent.Id));
        await Expect.StatusAsync(HttpStatusCode.OK, await colleague.AssignAsync(theirs.Id, colleague.Id));

        // The client cannot name someone else: there is no such parameter, and extra ones are ignored.
        var mineView = await ListAsync(agent, $"search={_mark}&assignment=Mine&assigneeId={colleague.Id}&userId={colleague.Id}");
        var unassigned = await ListAsync(agent, $"search={_mark}&assignment=Unassigned");
        var all = await ListAsync(agent, $"search={_mark}&assignment=All");

        Assert.Equal([mine.Id], mineView.Ids);
        Assert.Equal([free.Id], unassigned.Ids);
        Assert.Equal(3, all.TotalCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("assignment=All")]
    [InlineData("assignment=Mine")]
    [InlineData("assignment=Unassigned")]
    [InlineData("status=Open&priority=Medium&categoryId=2")]
    [InlineData("search=%25")]
    [InlineData("sort=Priority&direction=Asc&pageSize=100")]
    public async Task No_filter_shows_a_requester_someone_elses_ticket(string query)
    {
        var ana = await SignInAsync(Roles.Requester);
        var bruno = await SignInAsync(Roles.Requester);
        var own = await OpenAsync(ana, "own");
        var other = await OpenAsync(bruno, "other");

        foreach (var search in new[] { "", $"search=%23{other.Number}&", $"search={_mark}&" })
        {
            var page = await ListAsync(ana, search + query);

            Assert.DoesNotContain(other.Id, page.Ids);
            Assert.True(page.TotalCount <= 1);
            Assert.All(page.Ids, id => Assert.Equal(own.Id, id));
        }
    }

    [Theory]
    [InlineData("status=Deleted")]
    [InlineData("status=1")]
    [InlineData("status=Open,Closed")]
    [InlineData("priority=Critical")]
    [InlineData("priority=4")]
    [InlineData("categoryId=0")]
    [InlineData("categoryId=network")]
    [InlineData("assignment=Theirs")]
    [InlineData("sort=Title")]
    [InlineData("direction=Up")]
    [InlineData("search=%00")]
    [InlineData("page=0")]
    [InlineData("page=1000001")]
    [InlineData("pageSize=101")]
    public async Task Invalid_parameters_are_rejected(string query)
    {
        var requester = await SignInAsync(Roles.Requester);

        var response = await requester.Client.GetAsync($"/api/tickets?{query}", Token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_search_term_has_a_maximum_length_after_trimming()
    {
        var requester = await SignInAsync(Roles.Requester);

        var longest = await requester.Client.GetAsync($"/api/tickets?search=%20{new string('a', 100)}%20", Token);
        var tooLong = await requester.Client.GetAsync($"/api/tickets?search={new string('a', 101)}", Token);

        Assert.Equal(HttpStatusCode.OK, longest.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
    }

    [Theory]
    [InlineData("Updated")]
    [InlineData("Created")]
    [InlineData("Priority")]
    public async Task Ties_are_broken_by_id_so_pages_neither_repeat_nor_skip(string sort)
    {
        // The same instant and priority for all: only the id can order them.
        var clock = new FixedClock(new DateTimeOffset(2003, 4, 5, 6, 7, 8, TimeSpan.Zero));
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, clock: clock);
        var requester = await Person.SignInAsync(factory, Roles.Requester, "Rita");
        var ids = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            ids.Add((await OpenAsync(requester, $"tie {i}")).Id);
        }

        // PostgreSQL orders uuids byte by byte, which is the order of their text form.
        var ascending = ids.OrderBy(id => id.ToString(), StringComparer.Ordinal).ToArray();

        foreach (var (direction, expected) in new[] { ("Asc", ascending), ("Desc", ascending.Reverse().ToArray()) })
        {
            var seen = new List<Guid>();
            for (var page = 1; page <= 4; page++)
            {
                seen.AddRange((await ListAsync(
                    requester, $"sort={sort}&direction={direction}&pageSize=1&page={page}")).Ids);
            }

            Assert.Equal(expected, seen);
        }
    }

    [Fact]
    public async Task Each_order_works_in_both_directions()
    {
        var clock = new SteppingClock(new DateTimeOffset(2004, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, clock: clock);
        var requester = await Person.SignInAsync(factory, Roles.Requester, "Rita");
        var first = (await OpenAsync(requester, "first", priority: "Medium")).Id;
        var second = (await OpenAsync(requester, "second", priority: "Urgent")).Id;
        var third = (await OpenAsync(requester, "third", priority: "Low")).Id;
        // A comment makes the first ticket the most recently updated.
        await Expect.StatusAsync(HttpStatusCode.Created, await requester.CommentAsync(first, "Still happening."));

        var cases = new (string Sort, Guid[] Ascending)[]
        {
            ("Updated", [second, third, first]),
            ("Created", [first, second, third]),
            ("Priority", [third, first, second]),
            ("Number", [first, second, third]),
        };

        foreach (var (sort, ascending) in cases)
        {
            Assert.Equal(ascending, (await ListAsync(requester, $"sort={sort}&direction=Asc")).Ids);
            Assert.Equal(ascending.Reverse(), (await ListAsync(requester, $"sort={sort}&direction=Desc")).Ids);
        }

        // Most recently updated first is the default.
        Assert.Equal([first, third, second], (await ListAsync(requester, "")).Ids);
    }

    private async Task<Person> SignInAsync(string role) => await Person.SignInAsync(_factory, role, role);

    private async Task<(Guid Id, int Number)> OpenAsync(
        Person requester, string title, int categoryId = 2, string priority = "Medium")
    {
        var response = await requester.SendAsync(
            HttpMethod.Post,
            "/api/tickets",
            new { title = $"{_mark} {title}", description = "It fails.", categoryId, priority });
        var ticket = await Expect.StatusAsync(HttpStatusCode.Created, response);

        return (ticket.GetProperty("id").GetGuid(), ticket.GetProperty("number").GetInt32());
    }

    private static async Task<(Guid[] Ids, int TotalCount)> ListAsync(Person person, string query)
    {
        var page = await person.Client.GetFromJsonAsync<JsonElement>($"/api/tickets?{query}", Token);

        return (
            [.. page.GetProperty("items").EnumerateArray().Select(t => t.GetProperty("id").GetGuid())],
            page.GetProperty("totalCount").GetInt32());
    }

    /// <summary>One second later every time it is read.</summary>
    private sealed class SteppingClock(DateTimeOffset start) : TimeProvider
    {
        private long _reads;

        public override DateTimeOffset GetUtcNow() => start.AddSeconds(Interlocked.Increment(ref _reads));
    }
}
