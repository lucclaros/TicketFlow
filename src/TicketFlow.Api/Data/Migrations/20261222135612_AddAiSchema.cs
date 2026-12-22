using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Pgvector;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAiSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // scripts/setup-ai.sql creates the vector extension and the AI service's group role, as a superuser:
            // the owner of the database can create neither (AD-03). Without them, stop with a message that says
            // what to run, before anything else changes.
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_extension WHERE extname = 'vector') THEN
                        RAISE EXCEPTION 'The vector extension is missing in database "%". Run scripts/setup-ai.sql as a PostgreSQL superuser first: see README.md.',
                            current_database();
                    END IF;
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'ticketflow_ai_access') THEN
                        RAISE EXCEPTION 'The role ticketflow_ai_access is missing. Run scripts/setup-ai.sql as a PostgreSQL superuser first: see README.md.';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.EnsureSchema(
                name: "ai");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .Annotation("Npgsql:PostgresExtension:vector", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateTable(
                name: "KbDocuments",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Audience = table.Column<string>(type: "text", nullable: false),
                    FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    SizeBytes = table.Column<int>(type: "integer", nullable: false),
                    FileHash = table.Column<byte[]>(type: "bytea", nullable: false),
                    NormalizedHash = table.Column<byte[]>(type: "bytea", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KbDocuments", x => x.Id);
                    table.CheckConstraint("CK_KbDocuments_Audience", "\"Audience\" IN ('Staff', 'Everyone')");
                    table.CheckConstraint("CK_KbDocuments_FileHash", "octet_length(\"FileHash\") = 32");
                    table.CheckConstraint("CK_KbDocuments_FileName", "btrim(\"FileName\") <> ''");
                    table.CheckConstraint("CK_KbDocuments_NormalizedHash", "\"NormalizedHash\" IS NULL OR octet_length(\"NormalizedHash\") = 32");
                    table.CheckConstraint("CK_KbDocuments_SizeBytes", "\"SizeBytes\" BETWEEN 1 AND 5242880");
                    table.CheckConstraint("CK_KbDocuments_Status", "\"Status\" IN ('Pending', 'Ready', 'Failed')");
                    table.CheckConstraint("CK_KbDocuments_Title", "btrim(\"Title\") <> ''");
                });

            migrationBuilder.CreateTable(
                name: "TicketEmbeddings",
                schema: "ai",
                columns: table => new
                {
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    Embedding = table.Column<Vector>(type: "vector(768)", nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TicketEmbeddings", x => x.TicketId);
                    table.CheckConstraint("CK_TicketEmbeddings_Model", "btrim(\"Model\") <> ''");
                    table.ForeignKey(
                        name: "FK_TicketEmbeddings_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "IngestionJobs",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    Error = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IngestionJobs", x => x.Id);
                    table.CheckConstraint("CK_IngestionJobs_Attempts", "\"Attempts\" >= 0");
                    table.CheckConstraint("CK_IngestionJobs_FinishedAt", "\"FinishedAt\" IS NULL OR (\"StartedAt\" IS NOT NULL AND \"FinishedAt\" >= \"StartedAt\")");
                    table.CheckConstraint("CK_IngestionJobs_Kind", "\"Kind\" IN ('Ingest', 'Reindex')");
                    table.CheckConstraint("CK_IngestionJobs_Status", "\"Status\" IN ('Queued', 'Running', 'Succeeded', 'Failed')");
                    table.ForeignKey(
                        name: "FK_IngestionJobs_KbDocuments_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "ai",
                        principalTable: "KbDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KbChunks",
                schema: "ai",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false),
                    Heading = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Page = table.Column<int>(type: "integer", nullable: true),
                    StartOffset = table.Column<int>(type: "integer", nullable: false),
                    EndOffset = table.Column<int>(type: "integer", nullable: false),
                    Embedding = table.Column<Vector>(type: "vector(768)", nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KbChunks", x => x.Id);
                    table.CheckConstraint("CK_KbChunks_Model", "btrim(\"Model\") <> ''");
                    table.CheckConstraint("CK_KbChunks_Offsets", "\"StartOffset\" >= 0 AND \"EndOffset\" > \"StartOffset\"");
                    table.CheckConstraint("CK_KbChunks_Ordinal", "\"Ordinal\" >= 0");
                    table.CheckConstraint("CK_KbChunks_Page", "\"Page\" IS NULL OR \"Page\" >= 1");
                    table.CheckConstraint("CK_KbChunks_Text", "btrim(\"Text\") <> ''");
                    table.ForeignKey(
                        name: "FK_KbChunks_KbDocuments_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "ai",
                        principalTable: "KbDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "KbDocumentFiles",
                schema: "ai",
                columns: table => new
                {
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Content = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_KbDocumentFiles", x => x.DocumentId);
                    table.CheckConstraint("CK_KbDocumentFiles_Content", "octet_length(\"Content\") BETWEEN 1 AND 5242880");
                    table.ForeignKey(
                        name: "FK_KbDocumentFiles_KbDocuments_DocumentId",
                        column: x => x.DocumentId,
                        principalSchema: "ai",
                        principalTable: "KbDocuments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IngestionJobs_DocumentId",
                schema: "ai",
                table: "IngestionJobs",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_KbChunks_DocumentId_Ordinal",
                schema: "ai",
                table: "KbChunks",
                columns: new[] { "DocumentId", "Ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_KbDocuments_FileHash",
                schema: "ai",
                table: "KbDocuments",
                column: "FileHash",
                unique: true);

            // What the AI service may do, through its group role, and nothing more (AD-03). On KbDocuments it
            // may update only the outcome of an ingestion (R-001-6). TicketEmbeddings, and everything in public,
            // stay out of its reach.
            migrationBuilder.Sql("""
                GRANT USAGE ON SCHEMA ai TO ticketflow_ai_access;
                GRANT SELECT ON ai."KbDocuments" TO ticketflow_ai_access;
                GRANT UPDATE ("Status", "NormalizedHash", "Error") ON ai."KbDocuments" TO ticketflow_ai_access;
                GRANT SELECT ON ai."KbDocumentFiles" TO ticketflow_ai_access;
                GRANT SELECT, INSERT, UPDATE, DELETE ON ai."KbChunks" TO ticketflow_ai_access;
                GRANT SELECT, UPDATE ON ai."IngestionJobs" TO ticketflow_ai_access;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IngestionJobs",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "KbChunks",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "KbDocumentFiles",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "TicketEmbeddings",
                schema: "ai");

            migrationBuilder.DropTable(
                name: "KbDocuments",
                schema: "ai");

            // The tables took their grants with them, and the schema takes its own. The vector extension stays:
            // scripts/setup-ai.sql created it, and only a superuser can drop it.
            migrationBuilder.DropSchema(
                name: "ai");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:vector", ",,");
        }
    }
}
