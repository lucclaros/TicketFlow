using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TicketFlow.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLlmCallError : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<decimal>(
                name: "Cost",
                table: "LlmCalls",
                type: "numeric(18,10)",
                precision: 18,
                scale: 10,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(12,6)",
                oldPrecision: 12,
                oldScale: 6);

            migrationBuilder.AddColumn<string>(
                name: "ErrorCode",
                table: "LlmCalls",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_LlmCalls_ErrorCode",
                table: "LlmCalls",
                sql: "btrim(\"ErrorCode\") <> ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_LlmCalls_ErrorCode",
                table: "LlmCalls");

            migrationBuilder.DropColumn(
                name: "ErrorCode",
                table: "LlmCalls");

            migrationBuilder.AlterColumn<decimal>(
                name: "Cost",
                table: "LlmCalls",
                type: "numeric(12,6)",
                precision: 12,
                scale: 6,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "numeric(18,10)",
                oldPrecision: 18,
                oldScale: 10);
        }
    }
}
