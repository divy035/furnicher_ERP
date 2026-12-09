using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Furniture.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLedgerAdjustmentCounter : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "DocumentCounters",
                columns: new[] { "DocumentType", "NextNumber", "PadLength", "Prefix" },
                values: new object[] { "LedgerAdjustment", 1L, 6, "ADJ-" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "DocumentCounters",
                keyColumn: "DocumentType",
                keyValue: "LedgerAdjustment");
        }
    }
}
