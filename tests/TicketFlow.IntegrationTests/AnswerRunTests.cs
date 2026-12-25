using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AiRuns;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// Answer runs (P3.2, T-018), with a stub AI service. They share the run queue, so they are in the collection of
/// <see cref="AiRunTests"/>, which runs alone.
/// </summary>
[Collection(nameof(AiRunTests))]
public sealed class AnswerRunTests : IAsyncLifetime
{
    private const string Url = "/api/kb/answers";
    private const string Question = "When does the reset link expire?";

    private readonly StubAiService _stub = new();
    private readonly ApiFactory _factory;
    private readonly List<Guid> _documents = [];
    private Person _agent = null!;

    public AnswerRunTests() => _factory = new ApiFactory(
        TestDatabase.ConnectionString,
        settings: new Dictionary<string, string?>
        {
            ["AiService:BaseUrl"] = "http://ai.test",
            ["AiService:ServiceKey"] = "answer-test-service-key-0123456789-abcdef",
            ["AiRuns:DispatcherEnabled"] = "true",
            ["AiRuns:PollSeconds"] = "1",
        },
        aiService: _stub);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        // A run left queued by an earlier test would reach this test's stub first (R-007-1).
        await using (var connection = new NpgsqlConnection(TestDatabase.ConnectionString))
        {
            await connection.OpenAsync(Token);
            await using var command = new NpgsqlCommand("""DELETE FROM "AiRuns" WHERE "Status" = 1""", connection);
            await command.ExecuteNonQueryAsync(Token);
        }

        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "Alex");
    }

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
    public async Task A_question_is_answered_with_its_sources()
    {
        var document = await AddDocumentAsync();
        Answers(Answered(document));

        var run = await AskAsync($"  {Question} ");

        Assert.Equal("Succeeded", run.GetProperty("status").GetString());
        Assert.Equal("Answer", run.GetProperty("kind").GetString());
        Assert.Equal(Question, run.GetProperty("question").GetString());
        Assert.Equal(JsonValueKind.Null, run.GetProperty("ticketId").ValueKind);
        var result = run.GetProperty("result");
        Assert.Equal("After one hour.", result.GetProperty("answer").GetString());
        Assert.Equal(document, Assert.Single(result.GetProperty("sources").EnumerateArray()).GetProperty("documentId").GetGuid());

        // The audiences come from the API, and no ticket is sent.
        var received = Assert.Single(_stub.Runs);
        Assert.Equal(
            $$"""{"runId":"{{received.RunId}}","kind":"answer","question":"{{Question}}","audiences":["Staff","Everyone"],"timeLimitSeconds":115}""",
            received.Body.GetRawText());
        await using var scope = _factory.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AccessTokens
            .AsNoTracking().SingleAsync(t => t.RunId == received.RunId, Token);
        Assert.Equal(["kb:read"], token.Scopes);
        Assert.NotNull(token.RevokedAt);
    }

    [Theory]
    [InlineData("no_sources")]
    [InlineData("not_in_sources")]
    [InlineData("invalid_answer")]
    public async Task An_abstention_is_a_result_with_its_reason(string reason)
    {
        Answers(new { answerable = false, reason, answer = (string?)null, sources = Array.Empty<object>() });

        var run = await AskAsync();

        Assert.Equal("Succeeded", run.GetProperty("status").GetString());
        Assert.Equal(reason, run.GetProperty("result").GetProperty("reason").GetString());
    }

    [Fact]
    public async Task An_answer_that_cites_a_missing_document_or_has_no_source_is_not_stored()
    {
        var document = await AddDocumentAsync();
        object[] invalid =
        [
            Answered(Guid.NewGuid()),
            Answered(document, Guid.NewGuid()),
            Answered(),
            new { answerable = true, reason = (string?)null, answer = " ", sources = new[] { Source(document) } },
            new { answerable = false, reason = "no_sources", answer = "Made up.", sources = Array.Empty<object>() },
            new { answerable = false, reason = "other", answer = (string?)null, sources = Array.Empty<object>() },
            new { answerable = true, reason = (string?)null, answer = "Yes.", sources = new object[] { new { title = "No ID" } } },
            new { summary = "Not an answer." },
        ];

        foreach (var result in invalid)
        {
            Answers(result);
            var run = await AskAsync();
            Assert.Equal("ai_error", run.GetProperty("errorCode").GetString());
            Assert.Equal(JsonValueKind.Null, run.GetProperty("result").ValueKind);
        }
    }

    [Fact]
    public async Task A_person_who_is_no_longer_staff_gets_no_answer()
    {
        // Demoted between the question and the dispatch: the run is stored as theirs, and queued directly.
        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        var id = Guid.CreateVersion7();
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            database.AiRuns.Add(new AiRun
            {
                Id = id,
                Kind = AiRunKind.Answer,
                Status = AiRunStatus.Queued,
                Question = Question,
                RequestedById = requester.Id,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await database.SaveChangesAsync(Token);
        }

        var run = await WaitAsync(async () =>
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AiRuns
                .AsNoTracking().SingleAsync(r => r.Id == id, Token);
            return stored.FinishedAt is null ? null : stored;
        });

        Assert.Equal((AiRunStatus.Failed, "access_denied"), (run.Status, run.ErrorCode));
        Assert.Empty(_stub.Runs);
    }

    [Fact]
    public async Task Only_staff_ask_and_only_the_person_who_asked_reads_the_answer()
    {
        Answers(new { answerable = false, reason = "no_sources", answer = (string?)null, sources = Array.Empty<object>() });
        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        var admin = await Person.SignInAsync(_factory, Roles.Administrator, "Ada");

        await Expect.StatusAsync(
            HttpStatusCode.Forbidden, await requester.SendAsync(HttpMethod.Post, Url, new { question = Question }));
        var id = (await AskAsync()).GetProperty("id").GetGuid();
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "ai_run_not_found", await admin.Client.GetAsync($"/api/ai/runs/{id}", Token));
        Assert.Equal(HttpStatusCode.Forbidden, (await requester.Client.GetAsync($"/api/ai/runs/{id}", Token)).StatusCode);
    }

    [Fact]
    public async Task An_invalid_question_and_an_answer_run_on_a_ticket_answer_400()
    {
        foreach (var question in new[] { null, "", "  ", "a\0b", new string('x', 501) })
        {
            await Expect.StatusAsync(
                HttpStatusCode.BadRequest, await _agent.SendAsync(HttpMethod.Post, Url, new { question }));
        }

        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        var ticket = await requester.OpenTicketAsync();
        await Expect.StatusAsync(
            HttpStatusCode.BadRequest,
            await _agent.SendAsync(HttpMethod.Post, $"/api/tickets/{ticket}/ai/runs", new { kind = "Answer" }));
        Assert.Empty(_stub.Runs);
    }

    [Theory]
    [InlineData(1, false, true)]
    [InlineData(2, false, false)]
    [InlineData(2, true, true)]
    public async Task The_database_ties_a_run_to_a_ticket_or_a_question(int kind, bool withTicket, bool withQuestion)
    {
        var requester = await Person.SignInAsync(_factory, Roles.Requester, "Rita");
        Guid? ticket = withTicket ? await requester.OpenTicketAsync() : null;
        await using var scope = _factory.Services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        database.AiRuns.Add(new AiRun
        {
            Id = Guid.CreateVersion7(),
            Kind = (AiRunKind)kind,
            Status = AiRunStatus.Queued,
            TicketId = ticket,
            Question = withQuestion ? Question : null,
            RequestedById = _agent.Id,
            CreatedAt = DateTimeOffset.UtcNow,
        });

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync(Token));

        Assert.Equal(PostgresErrorCodes.CheckViolation, Assert.IsType<PostgresException>(error.InnerException).SqlState);
    }

    private static object Answered(params Guid[] documents) => new
    {
        answerable = true,
        reason = (string?)null,
        answer = "After one hour.",
        sources = documents.Select(Source).ToArray(),
    };

    private static object Source(Guid document) => new
    {
        chunkId = Guid.NewGuid(),
        documentId = document,
        title = "Password reset",
        heading = "Reset > Link",
        page = (int?)null,
        text = "The link expires after one hour.",
        similarity = 0.8,
    };

    private void Answers(object result) => _stub.OnRun = (_, _) =>
    {
        var answer = StubAiService.Succeeded();
        answer["result"] = result;
        return Task.FromResult(StubAiService.Answer(answer));
    };

    private async Task<JsonElement> AskAsync(string question = Question)
    {
        var started = await Expect.StatusAsync(
            HttpStatusCode.Accepted, await _agent.SendAsync(HttpMethod.Post, Url, new { question }));
        var id = started.GetProperty("id").GetGuid();
        var over = await WaitAsync<object>(async () =>
        {
            var run = await Expect.StatusAsync(HttpStatusCode.OK, await _agent.Client.GetAsync($"/api/ai/runs/{id}", Token));
            return run.GetProperty("status").GetString() is "Succeeded" or "Failed" ? run : null;
        });
        return (JsonElement)over;
    }

    private static async Task<T> WaitAsync<T>(Func<Task<T?>> read)
        where T : class
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            if (await read() is { } value)
            {
                return value;
            }

            Assert.True(DateTime.UtcNow < deadline, "The run did not end in 30 s.");
            await Task.Delay(50, Token);
        }
    }

    private async Task<Guid> AddDocumentAsync()
    {
        var document = new KbDocument
        {
            Id = Guid.CreateVersion7(),
            Title = "Password reset",
            Audience = KbAudience.Staff,
            FileName = "reset.md",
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
