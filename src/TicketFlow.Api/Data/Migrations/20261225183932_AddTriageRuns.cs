using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTriageRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Kind",
                table: "AiRuns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Kind",
                table: "AiRuns",
                sql: "\"Kind\" IN (1, 2, 3)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Kind",
                table: "AiRuns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Kind",
                table: "AiRuns",
                sql: "\"Kind\" IN (1, 2)");
        }
    }
}
