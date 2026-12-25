using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddKbDocumentSourceTicket : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SourceTicketId",
                schema: "ai",
                table: "KbDocuments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_KbDocuments_SourceTicketId",
                schema: "ai",
                table: "KbDocuments",
                column: "SourceTicketId",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_KbDocuments_SourceTicketId",
                schema: "ai",
                table: "KbDocuments",
                sql: "\"SourceTicketId\" IS NULL OR \"Audience\" = 'Staff'");

            migrationBuilder.AddForeignKey(
                name: "FK_KbDocuments_Tickets_SourceTicketId",
                schema: "ai",
                table: "KbDocuments",
                column: "SourceTicketId",
                principalTable: "Tickets",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_KbDocuments_Tickets_SourceTicketId",
                schema: "ai",
                table: "KbDocuments");

            migrationBuilder.DropIndex(
                name: "IX_KbDocuments_SourceTicketId",
                schema: "ai",
                table: "KbDocuments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_KbDocuments_SourceTicketId",
                schema: "ai",
                table: "KbDocuments");

            migrationBuilder.DropColumn(
                name: "SourceTicketId",
                schema: "ai",
                table: "KbDocuments");
        }
    }
}
