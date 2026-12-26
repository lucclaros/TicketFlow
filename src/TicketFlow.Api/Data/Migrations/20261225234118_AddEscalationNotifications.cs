using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEscalationNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EscalationNotifications",
                columns: table => new
                {
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    TicketId = table.Column<Guid>(type: "uuid", nullable: false),
                    Channel = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    UnclearAttempts = table.Column<int>(type: "integer", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ErrorCode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EscalationNotifications", x => x.ProposalId);
                    table.CheckConstraint("CK_EscalationNotifications_Attempts", "\"UnclearAttempts\" >= 0 AND \"UnclearAttempts\" <= \"Attempts\"");
                    table.CheckConstraint("CK_EscalationNotifications_Channel", "\"Channel\" BETWEEN 1 AND 2");
                    table.CheckConstraint("CK_EscalationNotifications_NextAttemptAt", "(\"Status\" = 1) = (\"NextAttemptAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_EscalationNotifications_SentAt", "(\"Status\" = 2) = (\"SentAt\" IS NOT NULL)");
                    table.CheckConstraint("CK_EscalationNotifications_Status", "\"Status\" BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_EscalationNotifications_ActionProposals_ProposalId",
                        column: x => x.ProposalId,
                        principalTable: "ActionProposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_EscalationNotifications_Tickets_TicketId",
                        column: x => x.TicketId,
                        principalTable: "Tickets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EscalationNotifications_NextAttemptAt",
                table: "EscalationNotifications",
                column: "NextAttemptAt",
                filter: "\"Status\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_EscalationNotifications_TicketId_CreatedAt",
                table: "EscalationNotifications",
                columns: new[] { "TicketId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EscalationNotifications");
        }
    }
}
