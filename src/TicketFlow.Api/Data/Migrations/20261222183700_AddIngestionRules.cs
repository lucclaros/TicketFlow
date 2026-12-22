using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddIngestionRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The rules the ingestion worker relies on (P2.2): at most one open job per document, and one
            // document per text (R-006-3). A succeeded run needs an end (R-007-2), and a job's timestamps
            // follow its status.
            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Lifecycle",
                table: "AiRuns");

            migrationBuilder.CreateIndex(
                name: "IX_KbDocuments_NormalizedHash",
                schema: "ai",
                table: "KbDocuments",
                column: "NormalizedHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IngestionJobs_DocumentId_Open",
                schema: "ai",
                table: "IngestionJobs",
                column: "DocumentId",
                unique: true,
                filter: "\"Status\" IN ('Queued', 'Running')");

            migrationBuilder.AddCheckConstraint(
                name: "CK_IngestionJobs_Lifecycle",
                schema: "ai",
                table: "IngestionJobs",
                sql: "(\"Status\" = 'Queued' AND \"FinishedAt\" IS NULL) OR (\"Status\" = 'Running' AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NULL) OR (\"Status\" IN ('Succeeded', 'Failed') AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Lifecycle",
                table: "AiRuns",
                sql: "(\"Status\" = 1 AND \"StartedAt\" IS NULL AND \"FinishedAt\" IS NULL AND \"Result\" IS NULL) OR (\"Status\" = 2 AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NULL AND \"Result\" IS NULL) OR (\"Status\" = 3 AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NOT NULL AND \"FinishedAt\" >= \"StartedAt\" AND \"Result\" IS NOT NULL) OR (\"Status\" = 4 AND \"FinishedAt\" IS NOT NULL AND \"Result\" IS NULL AND (\"StartedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\"))");

            // The AI service updates only the columns that record how a job went, so a fault in the worker
            // cannot point a job at another document or change its kind (R-006-1). The claim needs UPDATE on
            // one column only. AddAiSchema is applied already, so the change is a migration of its own.
            migrationBuilder.Sql("""
                REVOKE UPDATE ON ai."IngestionJobs" FROM ticketflow_ai_access;
                GRANT UPDATE ("Status", "Attempts", "Error", "StartedAt", "FinishedAt") ON ai."IngestionJobs"
                    TO ticketflow_ai_access;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                REVOKE UPDATE ("Status", "Attempts", "Error", "StartedAt", "FinishedAt") ON ai."IngestionJobs"
                    FROM ticketflow_ai_access;
                GRANT UPDATE ON ai."IngestionJobs" TO ticketflow_ai_access;
                """);

            migrationBuilder.DropIndex(
                name: "IX_KbDocuments_NormalizedHash",
                schema: "ai",
                table: "KbDocuments");

            migrationBuilder.DropIndex(
                name: "IX_IngestionJobs_DocumentId_Open",
                schema: "ai",
                table: "IngestionJobs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_IngestionJobs_Lifecycle",
                schema: "ai",
                table: "IngestionJobs");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AiRuns_Lifecycle",
                table: "AiRuns");

            migrationBuilder.AddCheckConstraint(
                name: "CK_AiRuns_Lifecycle",
                table: "AiRuns",
                sql: "(\"Status\" = 1 AND \"StartedAt\" IS NULL AND \"FinishedAt\" IS NULL AND \"Result\" IS NULL) OR (\"Status\" = 2 AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" IS NULL AND \"Result\" IS NULL) OR (\"Status\" = 3 AND \"StartedAt\" IS NOT NULL AND \"FinishedAt\" >= \"StartedAt\" AND \"Result\" IS NOT NULL) OR (\"Status\" = 4 AND \"FinishedAt\" IS NOT NULL AND \"Result\" IS NULL AND (\"StartedAt\" IS NULL OR \"FinishedAt\" >= \"StartedAt\"))");
        }
    }
}
