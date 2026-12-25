using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddActionProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RunId",
                table: "TicketHistory",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "TicketVersion",
                table: "AiRuns",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ActionProposals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    Rationale = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecidedById = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ActionProposals", x => x.Id);
                    table.CheckConstraint("CK_ActionProposals_Decision", "(\"Status\" IN (2, 3)) = (\"DecidedById\" IS NOT NULL) AND (\"Status\" IN (2, 3)) = (\"DecidedAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_ActionProposals_ExpiresAt", "\"ExpiresAt\" > \"CreatedAt\"");
                    table.CheckConstraint("CK_ActionProposals_Kind", "\"Kind\" BETWEEN 1 AND 5");
                    table.CheckConstraint("CK_ActionProposals_Rationale", "btrim(\"Rationale\") <> ''");
                    table.CheckConstraint("CK_ActionProposals_Status", "\"Status\" BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_ActionProposals_AiRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AiRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ActionProposals_AspNetUsers_DecidedById",
                        column: x => x.DecidedById,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TicketHistory_RunId",
                table: "TicketHistory",
                column: "RunId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_TicketVersion",
                table: "AiRuns",
                sql: "\"TicketVersion\" IS NULL OR (\"TicketId\" IS NOT NULL AND \"Status\" = 3)");

            migrationBuilder.CreateIndex(
                name: "IX_ActionProposals_DecidedById",
                table: "ActionProposals",
                column: "DecidedById");

            migrationBuilder.CreateIndex(
                name: "IX_ActionProposals_RunId_Ordinal",
                table: "ActionProposals",
                columns: new[] { "RunId", "Ordinal" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_TicketHistory_AiRuns_RunId",
                table: "TicketHistory",
                column: "RunId",
                principalTable: "AiRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TicketHistory_AiRuns_RunId",
                table: "TicketHistory");

            migrationBuilder.DropTable(
                name: "ActionProposals");

            migrationBuilder.DropIndex(
                name: "IX_TicketHistory_RunId",
                table: "TicketHistory");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_TicketVersion",
                table: "AiRuns");

            migrationBuilder.DropColumn(
                name: "RunId",
                table: "TicketHistory");

            migrationBuilder.DropColumn(
                name: "TicketVersion",
                table: "AiRuns");
        }
    }
}
