using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAiRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AccessTokens_KindFields",
                table: "AccessTokens");

            migrationBuilder.CreateTable(
                name: "AiRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: true),
                    RequestedById = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Error = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    Result = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiRuns", x => x.Id);
                    table.CheckConstraint("CK_AiRuns_Error", "(\"Status\" = 4) = (\"ErrorCode\" IS NOT NULL AND btrim(\"ErrorCode\") <> '') AND (\"Status\" = 4) = (\"Error\" IS NOT NULL AND btrim(\"Error\") <> '')");
                    table.CheckConstraint("CK_AiRuns_Kind", "\"Kind\" IN (1)");
                    table.CheckConstraint("CK_AiRuns_Lifecycle", "(\"Status\" = 1 AND \"StartedAt\" IS NULL AND \"FinishedAt\" IS NULL AND \"Result\" IS NULL) OR (\"Status\" = 2 AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NULL AND \"Result\" IS NULL) OR (\"Status\" = 3 AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" >= \"StartedAt\" AND \"Result\" IS NOT NULL) OR (\"Status\" = 4 AND \"FinishedAt\" IS NOT NULL AND \"Result\" IS NULL AND (\"StartedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\"))");
                    table.CheckConstraint("CK_AiRuns_Status", "\"Status\" BETWEEN 1 AND 4");
                    table.CheckConstraint("CK_AiRuns_Ticket", "\"Kind\" <> 1 OR \"TicketId\" IS NOT NULL");
                    table.ForeignKey(
                        name: "FK_AiRuns_AspNetUsers_RequestedById",
                        column: x => x.RequestedById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AiRuns_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AiRunSteps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Summary = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    DurationMs = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiRunSteps", x => x.Id);
                    table.CheckConstraint("CK_AiRunSteps_DurationMs", "\"DurationMs\" >= 0");
                    table.CheckConstraint("CK_AiRunSteps_Kind", "\"Kind\" IN (1, 2)");
                    table.CheckConstraint("CK_AiRunSteps_Name", "btrim(\"Name\") <> ''");
                    table.CheckConstraint("CK_AiRunSteps_Ordinal", "\"Ordinal\" >= 0");
                    table.ForeignKey(
                        name: "FK_AiRunSteps_AiRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AiRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LlmCalls",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    Provider = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Purpose = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    InputTokens = table.Column<int>(type: "integer", nullable: false),
                    OutputTokens = table.Column<int>(type: "integer", nullable: false),
                    LatencyMs = table.Column<double>(type: "double precision", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    Cost = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmCalls", x => x.Id);
                    table.CheckConstraint("CK_LlmCalls_Attempts", "\"Attempts\" >= 1");
                    table.CheckConstraint("CK_LlmCalls_Cost", "\"Cost\" >= 0");
                    table.CheckConstraint("CK_LlmCalls_LatencyMs", "\"LatencyMs\" >= 0");
                    table.CheckConstraint("CK_LlmCalls_Model", "btrim(\"Model\") <> ''");
                    table.CheckConstraint("CK_LlmCalls_Ordinal", "\"Ordinal\" >= 0");
                    table.CheckConstraint("CK_LlmCalls_Provider", "btrim(\"Provider\") <> ''");
                    table.CheckConstraint("CK_LlmCalls_Purpose", "btrim(\"Purpose\") <> ''");
                    table.CheckConstraint("CK_LlmCalls_Tokens", "\"InputTokens\" >= 0 AND \"OutputTokens\" >= 0");
                    table.ForeignKey(
                        name: "FK_LlmCalls_AiRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AiRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccessTokens_KindFields",
                table: "AccessTokens",
                sql: "(\"Kind\" = 1 AND \"RunId\" IS NOT NULL AND \"Name\" IS NULL) OR (\"Kind\" = 2 AND \"RunId\" IS NULL AND \"Name\" IS NOT NULL AND btrim(\"Name\") <> '')");

            migrationBuilder.CreateIndex(
                name: "IX_AiRuns_RequestedById",
                table: "AiRuns",
                column: "RequestedById");

            migrationBuilder.CreateIndex(
                name: "IX_AiRuns_Status_CreatedAt",
                table: "AiRuns",
                columns: new[] { "Status", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiRuns_TicketId_CreatedAt",
                table: "AiRuns",
                columns: new[] { "TicketId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AiRunSteps_RunId_Ordinal",
                table: "AiRunSteps",
                columns: new[] { "RunId", "Ordinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LlmCalls_RunId_Ordinal",
                table: "LlmCalls",
                columns: new[] { "RunId", "Ordinal" },
                unique: true);

            // The key needs every delegated token's run to exist. Before this migration, no code outside the
            // tests created delegated tokens, so only test leftovers can match (R-004, point 5).
            migrationBuilder.Sql(
                """
                DELETE FROM "AccessTokens" AS t
                WHERE t."Kind" = 1 AND NOT EXISTS (SELECT FROM "AiRuns" AS r WHERE r."Id" = t."RunId");
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_AccessTokens_AiRuns_RunId",
                table: "AccessTokens",
                column: "RunId",
                principalTable: "AiRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AccessTokens_AiRuns_RunId",
                table: "AccessTokens");

            migrationBuilder.DropTable(
                name: "AiRunSteps");

            migrationBuilder.DropTable(
                name: "LlmCalls");

            migrationBuilder.DropTable(
                name: "AiRuns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AccessTokens_KindFields",
                table: "AccessTokens");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccessTokens_KindFields",
                table: "AccessTokens",
                sql: "(\"Kind\" = 1 AND \"RunId\" IS NOT NULL AND \"Name\" IS NULL) OR (\"Kind\" = 2 AND \"RunId\" IS NULL AND btrim(\"Name\") <> '')");
        }
    }
}
