using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lumo.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class BayiBasvurusu : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_resellers_name",
                table: "resellers");

            migrationBuilder.AddColumn<DateTime>(
                name: "approved_at",
                table: "resellers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "logo_updated_at",
                table: "resellers",
                type: "timestamp with time zone",
                nullable: true);

            // Bu sürümden önce açılmış bayiler zaten onaylıdır.
            migrationBuilder.Sql("update resellers set approved_at = created_at, logo_updated_at = case when logo is null then null else now() end");

            migrationBuilder.CreateIndex(
                name: "ix_resellers_name",
                table: "resellers",
                column: "name",
                unique: true,
                filter: "deleted_at is null and approved_at is not null");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_resellers_name",
                table: "resellers");

            migrationBuilder.DropColumn(
                name: "approved_at",
                table: "resellers");

            migrationBuilder.DropColumn(
                name: "logo_updated_at",
                table: "resellers");

            migrationBuilder.CreateIndex(
                name: "ix_resellers_name",
                table: "resellers",
                column: "name",
                unique: true,
                filter: "deleted_at is null");
        }
    }
}
