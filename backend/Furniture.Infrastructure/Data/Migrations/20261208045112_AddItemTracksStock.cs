using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Furniture.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddItemTracksStock : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "TracksStock",
                table: "Items",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Items_Service_NoStock",
                table: "Items",
                sql: "[TracksStock] = 1 OR [CurrentStock] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Items_Service_NoStock",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "TracksStock",
                table: "Items");
        }
    }
}
