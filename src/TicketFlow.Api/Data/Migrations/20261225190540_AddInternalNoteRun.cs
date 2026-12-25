using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddInternalNoteRun : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "RunId",
                table: "TicketInternalNotes",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TicketInternalNotes_RunId",
                table: "TicketInternalNotes",
                column: "RunId");

            migrationBuilder.AddForeignKey(
                name: "FK_TicketInternalNotes_AiRuns_RunId",
                table: "TicketInternalNotes",
                column: "RunId",
                principalTable: "AiRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TicketInternalNotes_AiRuns_RunId",
                table: "TicketInternalNotes");

            migrationBuilder.DropIndex(
                name: "IX_TicketInternalNotes_RunId",
                table: "TicketInternalNotes");

            migrationBuilder.DropColumn(
                name: "RunId",
                table: "TicketInternalNotes");
        }
    }
}
