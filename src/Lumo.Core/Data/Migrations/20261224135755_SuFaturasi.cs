using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lumo.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class SuFaturasi : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "water_invoice_amount",
                table: "terms",
                type: "numeric",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "water_invoice_amount",
                table: "terms");
        }
    }
}
