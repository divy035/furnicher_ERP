using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Furniture.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddQuotationInvoiceLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "QuotationId",
                table: "Sales",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ItemName",
                table: "SaleLines",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(200)",
                oldMaxLength: 200);

            migrationBuilder.CreateIndex(
                name: "IX_Sales_QuotationId_Active",
                table: "Sales",
                column: "QuotationId",
                unique: true,
                filter: "[QuotationId] IS NOT NULL AND [Status] = 'Active'");

            migrationBuilder.AddForeignKey(
                name: "FK_Sales_Quotations_QuotationId",
                table: "Sales",
                column: "QuotationId",
                principalTable: "Quotations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sales_Quotations_QuotationId",
                table: "Sales");

            migrationBuilder.DropIndex(
                name: "IX_Sales_QuotationId_Active",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "QuotationId",
                table: "Sales");

            migrationBuilder.AlterColumn<string>(
                name: "ItemName",
                table: "SaleLines",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(300)",
                oldMaxLength: 300);
        }
    }
}
