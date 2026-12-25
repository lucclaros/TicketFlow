using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAnswerRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Kind",
                table: "AiRuns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Ticket",
                table: "AiRuns");

            migrationBuilder.AddColumn<string>(
                name: "Question",
                table: "AiRuns",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Kind",
                table: "AiRuns",
                sql: "\"Kind\" IN (1, 2)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Question",
                table: "AiRuns",
                sql: "(\"Kind\" = 2) = (\"Question\" IS NOT NULL AND btrim(\"Question\") <> '') AND (\"Kind\" = 2 OR \"Question\" IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Ticket",
                table: "AiRuns",
                sql: "(\"Kind\" = 2) = (\"TicketId\" IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Kind",
                table: "AiRuns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Question",
                table: "AiRuns");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Ticket",
                table: "AiRuns");

            migrationBuilder.DropColumn(
                name: "Question",
                table: "AiRuns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Kind",
                table: "AiRuns",
                sql: "\"Kind\" IN (1)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Ticket",
                table: "AiRuns",
                sql: "\"Kind\" <> 1 OR \"TicketId\" IS NOT NULL");
        }
    }
}
