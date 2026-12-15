using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTicketTransitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_TicketHistory_EventType",
                table: "TicketHistory");

            migrationBuilder.AddColumn<Guid>(
                name: "CommentId",
                table: "TicketHistory",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TicketComments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Body = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TicketComments", x => x.Id);
                    table.CheckConstraint("CK_TicketComments_Body", "btrim(\"Body\") <> ''");
                    table.ForeignKey(
                        name: "FK_TicketComments_AspNetUsers_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketComments_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tickets_Assignee",
                table: "Tickets",
                sql: "\"Status\" NOT IN (2, 3) OR \"AssigneeId\" IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Tickets_ResolvedAt",
                table: "Tickets",
                sql: "\"Status\" <> 4 OR \"ResolvedAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TicketHistory_CommentId",
                table: "TicketHistory",
                column: "CommentId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TicketHistory_EventType",
                table: "TicketHistory",
                sql: "\"EventType\" BETWEEN 1 AND 5");

            migrationBuilder.CreateIndex(
                name: "IX_TicketComments_AuthorId",
                table: "TicketComments",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketComments_TicketId_CreatedAt",
                table: "TicketComments",
                columns: new[] { "TicketId", "CreatedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_TicketHistory_TicketComments_CommentId",
                table: "TicketHistory",
                column: "CommentId",
                principalTable: "TicketComments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TicketHistory_TicketComments_CommentId",
                table: "TicketHistory");

            migrationBuilder.DropTable(
                name: "TicketComments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tickets_Assignee",
                table: "Tickets");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Tickets_ResolvedAt",
                table: "Tickets");

            migrationBuilder.DropIndex(
                name: "IX_TicketHistory_CommentId",
                table: "TicketHistory");

            migrationBuilder.DropCheckConstraint(
                name: "CK_TicketHistory_EventType",
                table: "TicketHistory");

            migrationBuilder.DropColumn(
                name: "CommentId",
                table: "TicketHistory");

            migrationBuilder.AddCheckConstraint(
                name: "CK_TicketHistory_EventType",
                table: "TicketHistory",
                sql: "\"EventType\" BETWEEN 1 AND 4");
        }
    }
}
