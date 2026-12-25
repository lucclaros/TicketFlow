using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pgvector;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.AccessTokens;
using TicketFlow.Api.Features.KnowledgeBase;
using TicketFlow.Api.Infrastructure.Cli;
using TicketFlow.Domain;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The classes that add knowledge-base documents run one after another: the list's tests count all of them.
/// </summary>
[CollectionDefinition(nameof(KnowledgeBaseApiTests))]
public sealed class KnowledgeBaseCollection;

/// <summary>
/// The knowledge base's documents through the API (P2.3, T-016). Every file holds this instance's tag, so no two
/// tests share bytes, and every document they add is deleted afterwards, with its jobs: the AI service's database
/// tests, which run next in CI, expect no open job.
/// </summary>
[Collection(nameof(KnowledgeBaseApiTests))]
public sealed class KnowledgeBaseApiTests : IAsyncLifetime
{
    private const string Url = "/api/kb/documents";

    private readonly ApiFactory _factory = new(TestDatabase.ConnectionString);
    private readonly string _tag = $"kbtest-{Guid.NewGuid():N}";
    private readonly List<Guid> _documents = [];
    private Person _admin = null!;
    private Person _agent = null!;
    private Person _requester = null!;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _admin = await Person.SignInAsync(_factory, Roles.Administrator, "KB Admin");
        _agent = await Person.SignInAsync(_factory, Roles.SupportAgent, "KB Agent");
        _requester = await Person.SignInAsync(_factory, Roles.Requester, "KB Requester");
    }

    public async ValueTask DisposeAsync()
    {
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            // The files, chunks and jobs go with their documents.
            var titles = DemoDocuments.All.Select(d => d.Title).ToArray();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().KbDocuments
                .Where(d => _documents.Contains(d.Id) || d.FileName.StartsWith(_tag) || titles.Contains(d.Title))
                .ExecuteDeleteAsync(CancellationToken.None);
        }

        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task An_upload_is_stored_with_a_queued_job_and_appears_in_the_detail_and_the_list()
    {
        var response = await UploadAsync(
            _admin, Text("# VPN\n\nConnect first."), "vpn.md", title: "  Connecting to the VPN  ", audience: "everyone");
        var created = await Expect.StatusAsync(HttpStatusCode.Created, response);

        var id = created.GetProperty("id").GetGuid();
        Assert.EndsWith($"{Url}/{id}", response.Headers.Location!.ToString());
        Assert.Equal("Connecting to the VPN", created.GetProperty("title").GetString());
        Assert.Equal("Everyone", created.GetProperty("audience").GetString());
        Assert.Equal($"{_tag}-vpn.md", created.GetProperty("fileName").GetString());
        Assert.Equal(KbFiles.Markdown, created.GetProperty("contentType").GetString());
        Assert.Equal("Pending", created.GetProperty("status").GetString());
        Assert.Equal(0, created.GetProperty("chunkCount").GetInt32());
        var job = created.GetProperty("latestJob");
        Assert.Equal(("Ingest", "Queued", 0), (job.GetProperty("kind").GetString(), job.GetProperty("status").GetString(), job.GetProperty("attempts").GetInt32()));

        // Agents read: the detail, with its jobs and chunks.
        var detail = await Expect.StatusAsync(HttpStatusCode.OK, await _agent.Client.GetAsync($"{Url}/{id}", Token));
        Assert.Equal(id, detail.GetProperty("document").GetProperty("id").GetGuid());
        Assert.Single(detail.GetProperty("jobs").EnumerateArray());
        Assert.Empty(detail.GetProperty("chunks").EnumerateArray());

        var page = await Expect.StatusAsync(HttpStatusCode.OK, await _agent.Client.GetAsync($"{Url}?pageSize=100", Token));
        Assert.Contains(page.GetProperty("items").EnumerateArray(), item => item.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task The_title_comes_from_the_file_name_and_the_audience_is_staff_unless_given()
    {
        var created = await Expect.StatusAsync(
            HttpStatusCode.Created, await UploadAsync(_admin, Text("Printers need a badge."), "printer-guide.txt"));

        Assert.Equal($"{_tag}-printer-guide", created.GetProperty("title").GetString());
        Assert.Equal("Staff", created.GetProperty("audience").GetString());
        Assert.Equal(KbFiles.PlainText, created.GetProperty("contentType").GetString());
    }

    [Fact]
    public async Task A_pdf_is_accepted_by_its_signature()
    {
        var created = await Expect.StatusAsync(
            HttpStatusCode.Created, await UploadAsync(_admin, Encoding.ASCII.GetBytes($"%PDF-1.4\n% {_tag}\n"), "guide.pdf"));

        Assert.Equal(KbFiles.Pdf, created.GetProperty("contentType").GetString());
    }

    [Fact]
    public async Task Staff_read_administrators_write_and_tokens_are_refused()
    {
        var id = await AddAsync("Access rules.");
        var anonymous = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Url, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.Client.GetAsync(Url, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await _requester.Client.GetAsync($"{Url}/{id}", Token)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _agent.Client.GetAsync(Url, Token)).StatusCode);

        foreach (var reader in new[] { _agent, _requester })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await UploadAsync(reader, Text("Not allowed."), "no.md")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Delete, $"{Url}/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(reader, HttpMethod.Post, $"{Url}/{id}/reindex")).StatusCode);
        }

        // An administrator's personal token, with every scope, reaches none of them.
        string token;
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            token = (await scope.ServiceProvider.GetRequiredService<AccessTokenService>().CreatePersonalAsync(
                _admin.Id, $"{_tag}-token", AccessTokenScopes.All, TimeSpan.FromDays(1), Token))!.Token;
        }

        foreach (var path in new[] { Url, $"{Url}/{id}" })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            await Expect.ProblemAsync(
                HttpStatusCode.Forbidden, "access_token_not_accepted", await anonymous.SendAsync(request, Token));
        }

        // Nothing was deleted or queued.
        var detail = await Expect.StatusAsync(HttpStatusCode.OK, await _admin.Client.GetAsync($"{Url}/{id}", Token));
        Assert.Single(detail.GetProperty("jobs").EnumerateArray());
    }

    [Fact]
    public async Task The_same_bytes_again_answer_409_with_the_document_that_has_them()
    {
        var content = Text("# Duplicate\n\nSame bytes.");
        var first = await Expect.StatusAsync(
            HttpStatusCode.Created, await UploadAsync(_admin, content, "first.md", title: "First"));

        var second = await Expect.StatusAsync(
            HttpStatusCode.Conflict, await UploadAsync(_admin, content, "second.txt", title: "Second"));

        Assert.Equal("kb_document_duplicate", second.GetProperty("code").GetString());
        Assert.Equal(first.GetProperty("id").GetGuid(), second.GetProperty("documentId").GetGuid());
        Assert.Equal("First", second.GetProperty("documentTitle").GetString());
        Assert.Equal(0, await CountAsync(db => db.KbDocuments.CountAsync(d => d.Title == "Second" && d.FileName.StartsWith(_tag), Token)));
    }

    public static TheoryData<string, string, string> RefusedFiles => new()
    {
        { "empty", "empty.md", "file" },
        { "too large", "large.txt", "file" },
        { "executable", "setup.exe", "file" },
        { "fake pdf", "fake.pdf", "file" },
        { "pdf named markdown", "real.md", "file" },
        { "invalid utf-8", "latin.txt", "file" },
        { "nul", "nul.txt", "file" },
        { "long name", new string('n', 252 - 40) + ".txt", "file" },
    };

    [Theory]
    [MemberData(nameof(RefusedFiles))]
    public async Task A_file_that_cannot_be_used_answers_400(string kind, string fileName, string field)
    {
        byte[] content = kind switch
        {
            "empty" => [],
            "too large" => Enumerable.Repeat((byte)'a', KbDocument.MaxFileBytes + 1).ToArray(),
            "fake pdf" => Text("Not a PDF."),
            "pdf named markdown" => Encoding.ASCII.GetBytes($"%PDF-1.4\n% {_tag}\n"),
            "invalid utf-8" => [.. Text("Caf"), 0xE9],
            "nul" => [.. Text("a"), 0, (byte)'b'],
            _ => Text("Plain."),
        };

        // The tag adds 40 characters to the name: the long one reaches 256.
        var response = await UploadAsync(_admin, content, fileName);

        await ExpectInvalidAsync(response, field);
    }

    [Fact]
    public async Task A_request_without_a_file_or_with_a_bad_title_or_audience_answers_400()
    {
        await ExpectInvalidAsync(await UploadAsync(_admin, null, "none.md", title: "No file"), "file");
        await ExpectInvalidAsync(await UploadAsync(_admin, Text("Title."), "t.md", title: new string('t', 201)), "title");
        await ExpectInvalidAsync(await UploadAsync(_admin, Text("Public."), "p.md", audience: "Public"), "audience");
        await ExpectInvalidAsync(await UploadAsync(_admin, Text("Number."), "n.md", audience: "1"), "audience");
        Assert.Equal(0, await CountAsync(db => db.KbDocuments.CountAsync(d => d.FileName.StartsWith(_tag), Token)));
    }

    [Theory]
    [InlineData("Line one\nline two")]
    [InlineData("Tab\there")]
    [InlineData("Line one\u2028line two")]
    [InlineData("Reversed \u202Etxt")]
    [InlineData("Isolated \u2066txt")]
    public async Task A_title_with_control_characters_or_direction_changes_answers_400(string title)
    {
        await ExpectInvalidAsync(await UploadAsync(_admin, Text("Title."), "t.md", title: title), "title");
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1024 * 1024, false)]
    [InlineData(1024 * 1024, true)]
    [InlineData(32 * 1024 * 1024, false)]
    [InlineData(32 * 1024 * 1024, true)]
    public async Task Any_file_over_the_limit_gets_the_same_error_on_its_field(int extraBytes, bool chunked)
    {
        // On Kestrel: it is a real connection, which the server could close before the client reads the answer.
        await using var factory = new ApiFactory(TestDatabase.ConnectionString);
        factory.UseKestrel(0);
        var admin = await Person.SignInAsync(factory, Roles.Administrator, "KB Admin");
        var content = new byte[KbDocument.MaxFileBytes + extraBytes];
        Array.Fill(content, (byte)'a');

        var response = await UploadAsync(admin, content, "large.txt", chunked: chunked);

        var problem = await Expect.StatusAsync(HttpStatusCode.BadRequest, response);
        var error = Assert.Single(problem.GetProperty("errors").EnumerateObject());
        Assert.Equal("file", error.Name, ignoreCase: true);
        Assert.Equal("The file is larger than 5 MB.", error.Value[0].GetString());
    }

    [Fact]
    public async Task Deleting_a_document_removes_its_file_chunks_and_jobs()
    {
        var id = await AddAsync("# Delete\n\nGone soon.");
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.KbChunks.AddRange(Chunk(id, 0), Chunk(id, 1));
            await db.SaveChangesAsync(Token);
        }

        var detail = await Expect.StatusAsync(HttpStatusCode.OK, await _agent.Client.GetAsync($"{Url}/{id}", Token));
        Assert.Equal(2, detail.GetProperty("chunks").GetArrayLength());
        Assert.Equal(2, detail.GetProperty("document").GetProperty("chunkCount").GetInt32());

        // Its job is still queued: that does not stop the delete (T-015's point 7).
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(_admin, HttpMethod.Delete, $"{Url}/{id}")).StatusCode);

        Assert.Equal(0, await CountAsync(db => db.KbDocumentFiles.CountAsync(f => f.DocumentId == id, Token)));
        Assert.Equal(0, await CountAsync(db => db.KbChunks.CountAsync(c => c.DocumentId == id, Token)));
        Assert.Equal(0, await CountAsync(db => db.IngestionJobs.CountAsync(j => j.DocumentId == id, Token)));
        await Expect.ProblemAsync(HttpStatusCode.NotFound, "kb_document_not_found", await _agent.Client.GetAsync($"{Url}/{id}", Token));
        await Expect.ProblemAsync(
            HttpStatusCode.NotFound, "kb_document_not_found", await SendAsync(_admin, HttpMethod.Delete, $"{Url}/{id}"));
    }

    [Fact]
    public async Task A_reindex_waits_until_the_open_job_ends()
    {
        var id = await AddAsync("# Reindex\n\nAgain.");

        // Queued, then running: 409.
        await Expect.ProblemAsync(HttpStatusCode.Conflict, "kb_job_open", await ReindexAsync(id));
        await SetJobsAsync(id, IngestionJobStatus.Running);
        await Expect.ProblemAsync(HttpStatusCode.Conflict, "kb_job_open", await ReindexAsync(id));

        await SetJobsAsync(id, IngestionJobStatus.Succeeded);
        var response = await ReindexAsync(id);
        var job = await Expect.StatusAsync(HttpStatusCode.Accepted, response);
        Assert.Equal(("Reindex", "Queued"), (job.GetProperty("kind").GetString(), job.GetProperty("status").GetString()));
        Assert.EndsWith($"{Url}/{id}", response.Headers.Location!.ToString());

        await Expect.ProblemAsync(HttpStatusCode.Conflict, "kb_job_open", await ReindexAsync(id));
        var detail = await Expect.StatusAsync(HttpStatusCode.OK, await _admin.Client.GetAsync($"{Url}/{id}", Token));
        Assert.Equal(
            ["Reindex", "Ingest"],
            detail.GetProperty("jobs").EnumerateArray().Select(j => j.GetProperty("kind").GetString()));
        Assert.Equal("Reindex", detail.GetProperty("document").GetProperty("latestJob").GetProperty("kind").GetString());

        await Expect.ProblemAsync(HttpStatusCode.NotFound, "kb_document_not_found", await ReindexAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Two_reindexes_at_once_queue_one_job()
    {
        var id = await AddAsync("# Race\n\nTwo at once.");
        await SetJobsAsync(id, IngestionJobStatus.Succeeded);

        var responses = await Task.WhenAll(ReindexAsync(id), ReindexAsync(id));

        Assert.Equal(
            [HttpStatusCode.Accepted, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).Order());
        Assert.Equal(1, await CountAsync(db => db.IngestionJobs.CountAsync(
            j => j.DocumentId == id && j.Status == IngestionJobStatus.Queued, Token)));
    }

    [Fact]
    public async Task The_list_is_newest_first_in_pages_and_filters_by_status()
    {
        var oldest = await AddAsync("One.");
        var middle = await AddAsync("Two.");
        var newest = await AddAsync("Three.");
        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().KbDocuments
                .Where(d => d.Id == middle)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(d => d.Status, KbDocumentStatus.Failed).SetProperty(d => d.Error, "Test."), Token);
        }

        var all = await ListAsync("pageSize=100");
        var ours = Ids(all).Where(new[] { oldest, middle, newest }.Contains).ToArray();
        Assert.Equal([newest, middle, oldest], ours);
        Assert.True(all.GetProperty("totalCount").GetInt32() >= 3);

        var second = await ListAsync("page=2&pageSize=1");
        Assert.Equal((2, 1), (second.GetProperty("page").GetInt32(), second.GetProperty("pageSize").GetInt32()));
        Assert.Single(second.GetProperty("items").EnumerateArray());
        Assert.Equal(all.GetProperty("totalCount").GetInt32(), second.GetProperty("totalCount").GetInt32());

        var failed = Ids(await ListAsync("status=failed&pageSize=100"));
        Assert.Contains(middle, failed);
        Assert.DoesNotContain(newest, failed);
        var pending = Ids(await ListAsync("status=Pending&pageSize=100"));
        Assert.Contains(newest, pending);
        Assert.DoesNotContain(middle, pending);

        foreach (var query in new[] { "pageSize=0", "pageSize=101", "page=0", "status=Done", "status=1" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await _agent.Client.GetAsync($"{Url}?{query}", Token)).StatusCode);
        }
    }

    [Fact]
    public async Task Demo_seed_adds_the_synthetic_documents_once()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var documents = scope.ServiceProvider.GetRequiredService<KbDocumentService>();
        var titles = DemoDocuments.All.Select(d => d.Title).ToArray();
        // What an interrupted run left behind: only this test adds these titles to the test database.
        await db.KbDocuments.Where(d => titles.Contains(d.Title)).ExecuteDeleteAsync(Token);

        Assert.Equal(DemoDocuments.All.Count, await DemoDocuments.AddMissingAsync(db, documents, Token));
        Assert.Equal(0, await DemoDocuments.AddMissingAsync(db, documents, Token));

        var stored = await db.KbDocuments.AsNoTracking().Where(d => titles.Contains(d.Title)).ToListAsync(Token);
        Assert.Equal(DemoDocuments.All.Count, stored.Count);
        Assert.All(stored, d => Assert.Equal((KbFiles.Markdown, KbDocumentStatus.Pending), (d.ContentType, d.Status)));
        Assert.Equal(
            DemoDocuments.All.Select(d => (d.Title, d.Audience)).Order(),
            stored.Select(d => (d.Title, d.Audience)).Order());
        var ids = stored.Select(d => d.Id).ToArray();
        Assert.Equal(DemoDocuments.All.Count, await db.IngestionJobs.CountAsync(
            j => ids.Contains(j.DocumentId) && j.Kind == IngestionJobKind.Ingest && j.Status == IngestionJobStatus.Queued, Token));
    }

    private byte[] Text(string text) => Encoding.UTF8.GetBytes($"{text}\n\n{_tag}\n");

    private async Task<Guid> AddAsync(string text)
    {
        var created = await Expect.StatusAsync(
            HttpStatusCode.Created, await UploadAsync(_admin, Text(text), $"{Guid.NewGuid():N}.md"));
        return created.GetProperty("id").GetGuid();
    }

    private async Task<HttpResponseMessage> UploadAsync(
        Person person, byte[]? content, string fileName, string? title = null, string? audience = null, bool chunked = false)
    {
        var form = new MultipartFormDataContent();
        if (content is not null)
        {
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "file", $"{_tag}-{fileName}");
        }

        if (title is not null)
        {
            form.Add(new StringContent(title), "title");
        }

        if (audience is not null)
        {
            form.Add(new StringContent(audience), "audience");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, Url) { Content = form };
        request.Headers.TransferEncodingChunked = chunked;
        request.Headers.Add("X-XSRF-TOKEN", await person.Client.GetAntiforgeryTokenAsync());
        var response = await person.Client.SendAsync(request, Token);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            _documents.Add(Guid.Parse(response.Headers.Location!.Segments[^1]));
        }

        return response;
    }

    private async Task<HttpResponseMessage> SendAsync(Person person, HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("X-XSRF-TOKEN", await person.Client.GetAntiforgeryTokenAsync());
        return await person.Client.SendAsync(request, Token);
    }

    private Task<HttpResponseMessage> ReindexAsync(Guid id) => SendAsync(_admin, HttpMethod.Post, $"{Url}/{id}/reindex");

    private async Task<JsonElement> ListAsync(string query) =>
        await Expect.StatusAsync(HttpStatusCode.OK, await _agent.Client.GetAsync($"{Url}?{query}", Token));

    private static Guid[] Ids(JsonElement page) =>
        [.. page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("id").GetGuid())];

    private static async Task ExpectInvalidAsync(HttpResponseMessage response, string field)
    {
        var problem = await Expect.StatusAsync(HttpStatusCode.BadRequest, response);
        Assert.Contains(
            problem.GetProperty("errors").EnumerateObject(),
            error => string.Equals(error.Name, field, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<int> CountAsync(Func<AppDbContext, Task<int>> count)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await count(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>What the worker would do: claim the document's jobs, or finish them.</summary>
    private async Task SetJobsAsync(Guid id, IngestionJobStatus status)
    {
        var now = DateTimeOffset.UtcNow;
        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().IngestionJobs
            .Where(j => j.DocumentId == id)
            .ExecuteUpdateAsync(
                s => s.SetProperty(j => j.Status, status)
                    .SetProperty(j => j.Attempts, 1)
                    .SetProperty(j => j.StartedAt, now)
                    .SetProperty(j => j.FinishedAt, status == IngestionJobStatus.Running ? null : now),
                Token);
    }

    private static KbChunk Chunk(Guid document, int ordinal)
    {
        var values = new float[AiSchema.EmbeddingDimensions];
        values[ordinal] = 1f;
        return new KbChunk
        {
            DocumentId = document,
            Ordinal = ordinal,
            Text = $"Chunk {ordinal}",
            StartOffset = 0,
            EndOffset = 10,
            Embedding = new Vector(values),
            Model = "nomic-embed-text",
        };
    }
}
