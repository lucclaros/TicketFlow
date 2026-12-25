using System.Globalization;
using System.Security.Cryptography;
using Npgsql;

namespace TicketFlow.IntegrationTests;

/// <summary>
/// The AI service's database role can do what AD-03 lists, and nothing else. These tests connect as the AI test
/// role, which <c>scripts/setup-ai.sql</c> creates as a member of the group role that the migrations grant
/// privileges to. Each test works on a document of its own, which the owner of the database creates and deletes.
/// </summary>
[Collection(nameof(KnowledgeBaseApiTests))]
public sealed class AiRoleTests : IAsyncLifetime
{
    private const string AccessRole = "ticketflow_ai_access";
    private const int Dimensions = 768;
    private static readonly byte[] FileContent = "# Printers\n"u8.ToArray();

    private readonly NpgsqlDataSource _owner = NpgsqlDataSource.Create(TestDatabase.ConnectionString);
    private readonly NpgsqlDataSource _ai = NpgsqlDataSource.Create(AiTestDatabase.ConnectionString);
    private readonly Guid _document = Guid.CreateVersion7();
    private readonly Guid _job = Guid.CreateVersion7();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await ExecuteAsync(
        _owner,
        """
        INSERT INTO ai."KbDocuments"
            ("Id", "Title", "Audience", "FileName", "ContentType", "SizeBytes", "FileHash", "Status", "CreatedAt")
        VALUES (@document, 'Printer guide', 'Staff', 'printers.md', 'text/markdown', @size, @hash, 'Pending', now());
        INSERT INTO ai."KbDocumentFiles" ("DocumentId", "Content") VALUES (@document, @content);
        INSERT INTO ai."IngestionJobs" ("Id", "DocumentId", "Kind", "Status", "Attempts", "CreatedAt")
        VALUES (@job, @document, 'Ingest', 'Queued', 0, now());
        """,
        ("document", _document),
        ("job", _job),
        ("size", FileContent.Length),
        ("hash", RandomNumberGenerator.GetBytes(32)),
        ("content", FileContent));

    public async ValueTask DisposeAsync()
    {
        // The file, the chunks and the job go with the document.
        await ExecuteAsync(_owner, """DELETE FROM ai."KbDocuments" WHERE "Id" = @document""", ("document", _document));
        await _ai.DisposeAsync();
        await _owner.DisposeAsync();
    }

    [Fact]
    public async Task The_group_role_holds_exactly_the_privileges_of_AD_03()
    {
        var granted = await QueryAsync(
            _owner,
            """
            SELECT 'table ' || n.nspname || '.' || c.relname || ' ' || a.privilege_type
            FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace, aclexplode(c.relacl) a
            WHERE a.grantee = @role::regrole
            UNION ALL
            SELECT 'column ' || n.nspname || '.' || c.relname || '.' || att.attname || ' ' || a.privilege_type
            FROM pg_attribute att
                JOIN pg_class c ON c.oid = att.attrelid
                JOIN pg_namespace n ON n.oid = c.relnamespace,
                aclexplode(att.attacl) a
            WHERE a.grantee = @role::regrole
            UNION ALL
            SELECT 'schema ' || n.nspname || ' ' || a.privilege_type
            FROM pg_namespace n, aclexplode(n.nspacl) a
            WHERE a.grantee = @role::regrole
            UNION ALL
            SELECT 'database ' || d.datname || ' ' || a.privilege_type
            FROM pg_database d, aclexplode(d.datacl) a
            WHERE a.grantee = @role::regrole
            """,
            ("role", AccessRole));

        // On IngestionJobs, only the columns that record how a job went (R-006-1).
        string[] expected =
        [
            "column ai.IngestionJobs.Attempts UPDATE",
            "column ai.IngestionJobs.Error UPDATE",
            "column ai.IngestionJobs.FinishedAt UPDATE",
            "column ai.IngestionJobs.StartedAt UPDATE",
            "column ai.IngestionJobs.Status UPDATE",
            "column ai.KbDocuments.Error UPDATE",
            "column ai.KbDocuments.NormalizedHash UPDATE",
            "column ai.KbDocuments.Status UPDATE",
            "schema ai USAGE",
            "table ai.IngestionJobs SELECT",
            "table ai.KbChunks DELETE",
            "table ai.KbChunks INSERT",
            "table ai.KbChunks SELECT",
            "table ai.KbChunks UPDATE",
            "table ai.KbDocumentFiles SELECT",
            "table ai.KbDocuments SELECT",
        ];
        Assert.Equal(expected, granted.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_login_role_only_belongs_to_the_group_and_connects_only_to_test_databases()
    {
        var plain = await QueryAsync(
            _ai,
            """
            SELECT (NOT (rolsuper OR rolcreatedb OR rolcreaterole OR rolreplication OR rolbypassrls) AND rolinherit)::text
            FROM pg_roles WHERE rolname = current_user
            """);
        Assert.Equal(["true"], plain);

        var groups = await QueryAsync(
            _ai,
            """
            SELECT r.rolname FROM pg_auth_members m JOIN pg_roles r ON r.oid = m.roleid
            WHERE m.member = (SELECT oid FROM pg_roles WHERE rolname = current_user)
            """);
        Assert.Equal([AccessRole], groups);

        // Its privileges come from the group only.
        var direct = await QueryAsync(
            _owner,
            """
            SELECT c.relname FROM pg_class c, aclexplode(c.relacl) a WHERE a.grantee = @role::regrole
            UNION ALL
            SELECT n.nspname FROM pg_namespace n, aclexplode(n.nspacl) a WHERE a.grantee = @role::regrole
            """,
            ("role", new NpgsqlConnectionStringBuilder(AiTestDatabase.ConnectionString).Username!));
        Assert.Empty(direct);

        var databases = await QueryAsync(
            _ai,
            """
            SELECT datname FROM pg_database
            WHERE (datname = 'ticketflow' OR datname LIKE 'ticketflow\_%')
                AND has_database_privilege(current_user, datname, 'CONNECT')
            """);
        Assert.Contains(new NpgsqlConnectionStringBuilder(TestDatabase.ConnectionString).Database, databases);
        Assert.All(databases, database => Assert.EndsWith("_test", database, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_role_reads_a_document_and_records_the_outcome_of_its_ingestion()
    {
        var content = await QueryAsync(
            _ai,
            """SELECT encode("Content", 'escape') FROM ai."KbDocumentFiles" WHERE "DocumentId" = @document""",
            ("document", _document));
        Assert.Equal(["# Printers\n"], content);

        var updated = await ExecuteAsync(
            _ai,
            """
            UPDATE ai."KbDocuments"
            SET "Status" = 'Failed', "NormalizedHash" = @hash, "Error" = 'The text duplicates another document.'
            WHERE "Id" = @document
            """,
            ("document", _document),
            ("hash", RandomNumberGenerator.GetBytes(32)));
        Assert.Equal(1, updated);

        var status = await QueryAsync(
            _ai, """SELECT "Status" FROM ai."KbDocuments" WHERE "Id" = @document""", ("document", _document));
        Assert.Equal(["Failed"], status);
    }

    [Fact]
    public async Task The_role_changes_nothing_else_in_documents_files_and_jobs()
    {
        var document = ("document", (object)_document);
        var job = ("job", (object)_job);

        await DeniedAsync(_ai, """UPDATE ai."KbDocuments" SET "Title" = 'Changed' WHERE "Id" = @document""", document);
        await DeniedAsync(_ai, """UPDATE ai."KbDocuments" SET "Audience" = 'Everyone' WHERE "Id" = @document""", document);
        await DeniedAsync(_ai, """INSERT INTO ai."KbDocuments" DEFAULT VALUES""");
        await DeniedAsync(_ai, """DELETE FROM ai."KbDocuments" WHERE "Id" = @document""", document);
        await DeniedAsync(_ai, """UPDATE ai."KbDocumentFiles" SET "Content" = '\x01' WHERE "DocumentId" = @document""", document);
        await DeniedAsync(_ai, """INSERT INTO ai."KbDocumentFiles" DEFAULT VALUES""");
        await DeniedAsync(_ai, """DELETE FROM ai."KbDocumentFiles" WHERE "DocumentId" = @document""", document);
        await DeniedAsync(_ai, """INSERT INTO ai."IngestionJobs" DEFAULT VALUES""");
        await DeniedAsync(_ai, """DELETE FROM ai."IngestionJobs" WHERE "DocumentId" = @document""", document);

        // A job keeps its document and its kind (R-006-1).
        await DeniedAsync(_ai, """UPDATE ai."IngestionJobs" SET "DocumentId" = gen_random_uuid() WHERE "Id" = @job""", job);
        await DeniedAsync(_ai, """UPDATE ai."IngestionJobs" SET "Kind" = 'Reindex' WHERE "Id" = @job""", job);
        await DeniedAsync(_ai, """UPDATE ai."IngestionJobs" SET "CreatedAt" = now() WHERE "Id" = @job""", job);
        await DeniedAsync(_ai, """UPDATE ai."IngestionJobs" SET "Id" = gen_random_uuid() WHERE "Id" = @job""", job);
    }

    [Fact]
    public async Task The_role_writes_and_searches_chunks_with_the_vector_type_and_its_operators()
    {
        foreach (var ordinal in new[] { 0, 1, 2 })
        {
            // No ID: the database generates it.
            await ExecuteAsync(
                _ai,
                """
                INSERT INTO ai."KbChunks"
                    ("DocumentId", "Ordinal", "Text", "StartOffset", "EndOffset", "Embedding", "Model")
                VALUES (@document, @ordinal, @text, 0, 10, @embedding::vector, 'nomic-embed-text')
                """,
                ("document", _document),
                ("ordinal", ordinal),
                ("text", $"Chunk {ordinal}"),
                ("embedding", Vector((ordinal, 1f))));
        }

        // The nearest chunks first, by cosine distance, with the audience filter, as retrieval does (AD-10).
        var nearest = await QueryAsync(
            _ai,
            """
            SELECT c."Ordinal"::text
            FROM ai."KbChunks" c JOIN ai."KbDocuments" d ON d."Id" = c."DocumentId"
            WHERE d."Id" = @document AND d."Audience" = 'Staff' AND vector_dims(c."Embedding") = 768
            ORDER BY c."Embedding" <=> @query::vector
            """,
            ("document", _document),
            ("query", Vector((0, 0.1f), (1, 1f))));
        Assert.Equal(["1", "0", "2"], nearest);

        var replaced = await ExecuteAsync(
            _ai,
            """
            UPDATE ai."KbChunks" SET "Text" = 'Chunk 1, again', "Embedding" = @embedding::vector
            WHERE "DocumentId" = @document AND "Ordinal" = 1
            """,
            ("document", _document),
            ("embedding", Vector((3, 1f))));
        Assert.Equal(1, replaced);

        var deleted = await ExecuteAsync(
            _ai, """DELETE FROM ai."KbChunks" WHERE "DocumentId" = @document""", ("document", _document));
        Assert.Equal(3, deleted);
    }

    [Fact]
    public async Task The_role_claims_a_job_with_skip_locked_and_completes_it()
    {
        await using (var connection = await _ai.OpenConnectionAsync(Token))
        await using (var transaction = await connection.BeginTransactionAsync(Token))
        {
            await using var claim = Command(
                connection,
                """
                SELECT "Id" FROM ai."IngestionJobs"
                WHERE "DocumentId" = @document AND "Status" = 'Queued'
                ORDER BY "CreatedAt"
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """,
                ("document", _document));
            Assert.Equal(_job, await claim.ExecuteScalarAsync(Token));

            await using var start = Command(
                connection,
                """
                UPDATE ai."IngestionJobs" SET "Status" = 'Running', "Attempts" = "Attempts" + 1, "StartedAt" = now()
                WHERE "Id" = @job
                """,
                ("job", _job));
            Assert.Equal(1, await start.ExecuteNonQueryAsync(Token));
            await transaction.CommitAsync(Token);
        }

        var completed = await ExecuteAsync(
            _ai,
            """UPDATE ai."IngestionJobs" SET "Status" = 'Succeeded', "FinishedAt" = now() WHERE "Id" = @job""",
            ("job", _job));
        Assert.Equal(1, completed);
    }

    [Fact]
    public async Task The_role_reads_no_table_in_public_and_not_the_ticket_embeddings()
    {
        var tables = await QueryAsync(
            _owner,
            """
            SELECT format('%I.%I', schemaname, tablename) FROM pg_tables
            WHERE schemaname = 'public' OR (schemaname = 'ai' AND tablename LIKE 'TicketEmbedding%')
            """);
        Assert.Contains("public.\"Tickets\"", tables);
        Assert.Contains("public.\"AspNetUsers\"", tables);
        Assert.Contains("ai.\"TicketEmbeddings\"", tables);
        Assert.Contains("ai.\"TicketEmbeddingJobs\"", tables);

        foreach (var table in tables)
        {
            await DeniedAsync(_ai, $"SELECT 1 FROM {table} LIMIT 1");
        }
    }

    [Fact]
    public async Task The_role_creates_no_temporary_table_but_the_owner_still_can()
    {
        // scripts/setup-ai.sql takes TEMPORARY away from PUBLIC, and the owner keeps its own (R-006-2).
        const string Privileges = """
            SELECT has_database_privilege(current_user, current_database(), 'CONNECT')::text || ' '
                || has_database_privilege(current_user, current_database(), 'TEMPORARY')::text
            """;
        Assert.Equal(["true false"], await QueryAsync(_ai, Privileges));
        await DeniedAsync(_ai, """CREATE TEMP TABLE "Unwanted" ("Id" integer)""");

        Assert.Equal(["true true"], await QueryAsync(_owner, Privileges));
        await ExecuteAsync(_owner, """CREATE TEMP TABLE "Wanted" ("Id" integer)""");
    }

    [Fact]
    public async Task The_role_creates_no_schema_or_table()
    {
        await DeniedAsync(_ai, """CREATE TABLE ai."Unwanted" ("Id" integer)""");
        await DeniedAsync(_ai, """CREATE TABLE public."Unwanted" ("Id" integer)""");
        await DeniedAsync(_ai, "CREATE SCHEMA unwanted");
    }

    /// <summary>A vector literal with the given entries set and the others zero.</summary>
    private static string Vector(params (int Index, float Value)[] entries)
    {
        var values = new float[Dimensions];
        foreach (var (index, value) in entries)
        {
            values[index] = value;
        }

        return "[" + string.Join(',', values.Select(v => v.ToString(CultureInfo.InvariantCulture))) + "]";
    }

    private static NpgsqlCommand Command(
        NpgsqlConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    private static async Task<int> ExecuteAsync(
        NpgsqlDataSource source, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await source.OpenConnectionAsync(Token);
        await using var command = Command(connection, sql, parameters);
        return await command.ExecuteNonQueryAsync(Token);
    }

    private static async Task<List<string>> QueryAsync(
        NpgsqlDataSource source, string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await source.OpenConnectionAsync(Token);
        await using var command = Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(Token);

        var rows = new List<string>();
        while (await reader.ReadAsync(Token))
        {
            rows.Add(reader.GetString(0));
        }

        return rows;
    }

    private static async Task DeniedAsync(
        NpgsqlDataSource source, string sql, params (string Name, object Value)[] parameters)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(source, sql, parameters));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
    }
}
