using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddGitHubIssues : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_ActionProposals_Kind",
                table: "ActionProposals");

            migrationBuilder.AlterColumn<Guid>(
                name: "AuthorId",
                table: "TicketInternalNotes",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateTable(
                name: "GitHubDeliveries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubDeliveries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "GitHubIssues",
                columns: table => new
                {
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    Repository = table.Column<string>(type: "character varying(140)", maxLength: 140, nullable: false),
                    Title = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Body = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    MarkerId = table.Column<Guid>(type: "uuid", nullable: false),
                    MayExist = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Number = table.Column<int>(type: "integer", nullable: true),
                    IsClosed = table.Column<bool>(type: "boolean", nullable: false),
                    StateAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubIssues", x => x.TicketId);
                    table.CheckConstraint("CK_GitHubIssues_Attempts", "\"Attempts\" >= 0");
                    table.CheckConstraint("CK_GitHubIssues_IsClosed", "NOT \"IsClosed\" OR \"Status\" = 2");
                    table.CheckConstraint("CK_GitHubIssues_NextAttemptAt", "(\"Status\" = 1) = (\"NextAttemptAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_GitHubIssues_Number", "(\"Status\" = 2) = (\"Number\" IS NOT NULL)");
                    table.CheckConstraint("CK_GitHubIssues_Status", "\"Status\" BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_GitHubIssues_ActionProposals_ProposalId",
                        column: x => x.ProposalId,
                        principalTable: "ActionProposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GitHubIssues_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_TicketInternalNotes_Author",
                table: "TicketInternalNotes",
                sql: "\"AuthorId\" IS NOT NULL OR \"RunId\" IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ActionProposals_Kind",
                table: "ActionProposals",
                sql: "\"Kind\" BETWEEN 1 AND 6");

            migrationBuilder.CreateIndex(
                name: "IX_GitHubDeliveries_ReceivedAt",
                table: "GitHubDeliveries",
                column: "ReceivedAt");

            migrationBuilder.CreateIndex(
                name: "IX_GitHubIssues_NextAttemptAt",
                table: "GitHubIssues",
                column: "NextAttemptAt",
                filter: "\"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_GitHubIssues_ProposalId",
                table: "GitHubIssues",
                column: "ProposalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GitHubIssues_Repository_Number",
                table: "GitHubIssues",
                columns: new[] { "Repository", "Number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GitHubDeliveries");

            migrationBuilder.DropTable(
                name: "GitHubIssues");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TicketInternalNotes_Author",
                table: "TicketInternalNotes");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ActionProposals_Kind",
                table: "ActionProposals");

            migrationBuilder.AlterColumn<Guid>(
                name: "AuthorId",
                table: "TicketInternalNotes",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_ActionProposals_Kind",
                table: "ActionProposals",
                sql: "\"Kind\" BETWEEN 1 AND 5");
        }
    }
}
