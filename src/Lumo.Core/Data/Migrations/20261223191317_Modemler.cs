using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lumo.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class Modemler : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "meters",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);

            migrationBuilder.AddColumn<DateOnly>(
                name: "last_auto_read_on",
                table: "buildings",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "device_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: true),
                    modem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    meter_id = table.Column<Guid>(type: "uuid", nullable: true),
                    detail = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_device_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_device_events_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "modems",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    imei = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: true),
                    building_id = table.Column<Guid>(type: "uuid", nullable: true),
                    activated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_data_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: true),
                    connected_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    heartbeat_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    address = table.Column<string>(type: "text", nullable: true),
                    reports_fault = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    search_text = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_modems", x => x.id);
                    table.ForeignKey(
                        name: "fk_modems_buildings_building_id",
                        column: x => x.building_id,
                        principalTable: "buildings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_modems_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "reading_batches",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: false),
                    reason = table.Column<int>(type: "integer", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reading_batches", x => x.id);
                    table.ForeignKey(
                        name: "fk_reading_batches_buildings_building_id",
                        column: x => x.building_id,
                        principalTable: "buildings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reading_batches_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "unknown_modems",
                columns: table => new
                {
                    imei = table.Column<string>(type: "text", nullable: false),
                    address = table.Column<string>(type: "text", nullable: true),
                    first_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_unknown_modems", x => x.imei);
                });

            migrationBuilder.CreateTable(
                name: "reading_jobs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meter_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    sort = table.Column<int>(type: "integer", nullable: false),
                    lease_owner = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    modem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    meter_number = table.Column<string>(type: "text", nullable: true),
                    failed_by = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    claims = table.Column<int>(type: "integer", nullable: false),
                    problem = table.Column<string>(type: "text", nullable: true),
                    finished_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_reading_jobs", x => x.id);
                    table.ForeignKey(
                        name: "fk_reading_jobs_meters_meter_id",
                        column: x => x.meter_id,
                        principalTable: "meters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reading_jobs_modems_modem_id",
                        column: x => x.modem_id,
                        principalTable: "modems",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reading_jobs_reading_batches_batch_id",
                        column: x => x.batch_id,
                        principalTable: "reading_batches",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_reading_jobs_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_meters_reached_by_modem_id",
                table: "meters",
                column: "reached_by_modem_id");

            migrationBuilder.CreateIndex(
                name: "ix_device_events_reseller_id",
                table: "device_events",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_device_events_reseller_id_created_at",
                table: "device_events",
                columns: new[] { "reseller_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_modems_building_id",
                table: "modems",
                column: "building_id");

            migrationBuilder.CreateIndex(
                name: "ix_modems_imei",
                table: "modems",
                column: "imei",
                unique: true,
                filter: "deleted_at is null");

            migrationBuilder.CreateIndex(
                name: "ix_modems_reseller_id",
                table: "modems",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_reading_batches_building_id_created_at",
                table: "reading_batches",
                columns: new[] { "building_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_reading_batches_reseller_id",
                table: "reading_batches",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_reading_jobs_batch_id",
                table: "reading_jobs",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_reading_jobs_building_id_status",
                table: "reading_jobs",
                columns: new[] { "building_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_reading_jobs_modem_id",
                table: "reading_jobs",
                column: "modem_id");

            migrationBuilder.CreateIndex(
                name: "ix_reading_jobs_open_meter",
                table: "reading_jobs",
                column: "meter_id",
                unique: true,
                filter: "status in (0, 1)");

            migrationBuilder.CreateIndex(
                name: "ix_reading_jobs_reseller_id",
                table: "reading_jobs",
                column: "reseller_id");

            migrationBuilder.AddForeignKey(
                name: "fk_meters_modems_reached_by_modem_id",
                table: "meters",
                column: "reached_by_modem_id",
                principalTable: "modems",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_meters_modems_reached_by_modem_id",
                table: "meters");

            migrationBuilder.DropTable(
                name: "device_events");

            migrationBuilder.DropTable(
                name: "reading_jobs");

            migrationBuilder.DropTable(
                name: "unknown_modems");

            migrationBuilder.DropTable(
                name: "modems");

            migrationBuilder.DropTable(
                name: "reading_batches");

            migrationBuilder.DropIndex(
                name: "ix_meters_reached_by_modem_id",
                table: "meters");

            migrationBuilder.DropColumn(
                name: "xmin",
                table: "meters");

            migrationBuilder.DropColumn(
                name: "last_auto_read_on",
                table: "buildings");
        }
    }
}
