using System.Net;
using TicketFlow.Api.Data;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>Every limit refuses in the same way: <c>429</c>, a code, and how long to wait.</summary>
public sealed class RateLimitTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sign_ins()
    {
        await using var factory = new ApiFactory(TestDatabase.ConnectionString, authenticationPermitsPerMinute: 1);
        var client = factory.CreateClient();
        var email = AuthClient.NewEmail();

        await Expect.StatusAsync(HttpStatusCode.Unauthorized, await client.LoginAsync(email));
        await ExpectRefusedAsync(await client.LoginAsync(email));
    }

    [Fact]
    public async Task Ai_runs()
    {
        await using var factory = NewFactory("RateLimiting:AiRunsPerMinute");
        var agent = await Person.SignInAsync(factory, Roles.SupportAgent, "Alex");

        // An empty question starts nothing, and is counted all the same.
        await Expect.StatusAsync(HttpStatusCode.BadRequest, await AskAsync(agent));
        await ExpectRefusedAsync(await AskAsync(agent));
    }

    [Fact]
    public async Task Searches_of_the_knowledge_base()
    {
        await using var factory = NewFactory("RateLimiting:KnowledgeBaseSearchesPerMinute");
        var agent = await Person.SignInAsync(factory, Roles.SupportAgent, "Alex");

        await Expect.StatusAsync(HttpStatusCode.BadRequest, await agent.Client.GetAsync("/api/kb/search", Token));
        await ExpectRefusedAsync(await agent.Client.GetAsync("/api/kb/search", Token));
    }

    private static ApiFactory NewFactory(string limit) => new(
        TestDatabase.ConnectionString, settings: new Dictionary<string, string?> { [limit] = "1" });

    private static Task<HttpResponseMessage> AskAsync(Person person) =>
        person.SendAsync(HttpMethod.Post, "/api/kb/answers", new { question = "" });

    private static async Task ExpectRefusedAsync(HttpResponseMessage response)
    {
        await Expect.ProblemAsync(HttpStatusCode.TooManyRequests, "rate_limited", response);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var wait = Assert.NotNull(response.Headers.RetryAfter?.Delta);
        Assert.InRange(wait.TotalSeconds, 1, 60);
    }
}
