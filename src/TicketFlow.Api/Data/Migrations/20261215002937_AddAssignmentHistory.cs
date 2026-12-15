using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAssignmentHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TicketHistory_EventType",
                table: "TicketHistory");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TicketHistory_EventType",
                table: "TicketHistory",
                sql: "\"EventType\" BETWEEN 1 AND 4");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TicketHistory_EventType",
                table: "TicketHistory");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TicketHistory_EventType",
                table: "TicketHistory",
                sql: "\"EventType\" IN (1)");
        }
    }
}
