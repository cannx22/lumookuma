using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lumo.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class Binalar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence<int>(
                name: "subscriber_nos",
                startValue: 1000001L);

            migrationBuilder.AddColumn<int>(
                name: "package_building_limit",
                table: "resellers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "package_ends_on",
                table: "resellers",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "package_meter_limit",
                table: "resellers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "package_starts_on",
                table: "resellers",
                type: "date",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "package_changes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_limit = table.Column<int>(type: "integer", nullable: true),
                    meter_limit = table.Column<int>(type: "integer", nullable: true),
                    starts_on = table.Column<DateOnly>(type: "date", nullable: true),
                    ends_on = table.Column<DateOnly>(type: "date", nullable: true),
                    changed_by = table.Column<Guid>(type: "uuid", nullable: true),
                    note = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_package_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_package_changes_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sites",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false, collation: "tr-x-icu"),
                    city_id = table.Column<int>(type: "integer", nullable: false),
                    district_id = table.Column<int>(type: "integer", nullable: true),
                    address = table.Column<string>(type: "text", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    search_text = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sites", x => x.id);
                    table.ForeignKey(
                        name: "fk_sites_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "buildings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "text", nullable: false, collation: "tr-x-icu"),
                    city_id = table.Column<int>(type: "integer", nullable: false),
                    district_id = table.Column<int>(type: "integer", nullable: true),
                    address = table.Column<string>(type: "text", nullable: true),
                    lower_calorific_value = table.Column<int>(type: "integer", nullable: false),
                    water_temperature = table.Column<int>(type: "integer", nullable: false),
                    gas_unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    water_unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    service_fee = table.Column<decimal>(type: "numeric", nullable: false),
                    manipulation_rate = table.Column<int>(type: "integer", nullable: false),
                    shared_rate = table.Column<int>(type: "integer", nullable: false),
                    invoice_day = table.Column<int>(type: "integer", nullable: false),
                    reading_every_days = table.Column<int>(type: "integer", nullable: true),
                    reset_via_network_layer = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    search_text = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_buildings", x => x.id);
                    table.ForeignKey(
                        name: "fk_buildings_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_buildings_sites_site_id",
                        column: x => x.site_id,
                        principalTable: "sites",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "flats",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subscriber_no = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('subscriber_nos')"),
                    number = table.Column<string>(type: "text", nullable: false),
                    sort_key = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<int>(type: "integer", nullable: false),
                    floor_area = table.Column<float>(type: "real", nullable: false),
                    floor = table.Column<int>(type: "integer", nullable: true),
                    facade = table.Column<string>(type: "text", nullable: true),
                    occupant_name = table.Column<string>(type: "text", nullable: true),
                    phone = table.Column<string>(type: "text", nullable: true),
                    email = table.Column<string>(type: "text", nullable: true),
                    phone_consent = table.Column<bool>(type: "boolean", nullable: false),
                    email_consent = table.Column<bool>(type: "boolean", nullable: false),
                    is_manager = table.Column<bool>(type: "boolean", nullable: false),
                    is_included_in_shared = table.Column<bool>(type: "boolean", nullable: false),
                    is_service_fee_exempt = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    search_text = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_flats", x => x.id);
                    table.ForeignKey(
                        name: "fk_flats_buildings_building_id",
                        column: x => x.building_id,
                        principalTable: "buildings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_flats_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "meters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: false),
                    flat_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<int>(type: "integer", nullable: false),
                    method = table.Column<int>(type: "integer", nullable: false),
                    room = table.Column<int>(type: "integer", nullable: true),
                    installed_on = table.Column<DateOnly>(type: "date", nullable: true),
                    first_index = table.Column<double>(type: "double precision", nullable: true),
                    last_index = table.Column<double>(type: "double precision", nullable: true),
                    first_reading_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    term_first_reading_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    term_last_reading_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    carried_usage = table.Column<double>(type: "double precision", nullable: false),
                    last_attempt_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_defective = table.Column<bool>(type: "boolean", nullable: false),
                    problem = table.Column<string>(type: "text", nullable: true),
                    flow_temp = table.Column<double>(type: "double precision", nullable: true),
                    return_temp = table.Column<double>(type: "double precision", nullable: true),
                    volume_flow = table.Column<double>(type: "double precision", nullable: true),
                    manufacturer = table.Column<string>(type: "text", nullable: true),
                    model_version = table.Column<int>(type: "integer", nullable: true),
                    use_fcb = table.Column<bool>(type: "boolean", nullable: true),
                    reached_by_modem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    sharing = table.Column<int>(type: "integer", nullable: false),
                    manipulation_rate = table.Column<int>(type: "integer", nullable: true),
                    sharing_is_persistent = table.Column<bool>(type: "boolean", nullable: false),
                    is_exempt = table.Column<bool>(type: "boolean", nullable: false),
                    exempt_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_meters", x => x.id);
                    table.ForeignKey(
                        name: "fk_meters_buildings_building_id",
                        column: x => x.building_id,
                        principalTable: "buildings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_meters_flats_flat_id",
                        column: x => x.flat_id,
                        principalTable: "flats",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_meters_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "meter_replacements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meter_id = table.Column<Guid>(type: "uuid", nullable: false),
                    old_number = table.Column<string>(type: "text", nullable: false),
                    new_number = table.Column<string>(type: "text", nullable: false),
                    old_first_index = table.Column<double>(type: "double precision", nullable: true),
                    old_last_index = table.Column<double>(type: "double precision", nullable: false),
                    new_first_index = table.Column<double>(type: "double precision", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_meter_replacements", x => x.id);
                    table.ForeignKey(
                        name: "fk_meter_replacements_meters_meter_id",
                        column: x => x.meter_id,
                        principalTable: "meters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_meter_replacements_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "readings",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meter_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meter_number = table.Column<string>(type: "text", nullable: false),
                    at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    source = table.Column<int>(type: "integer", nullable: false),
                    index = table.Column<double>(type: "double precision", nullable: false),
                    flow_temp = table.Column<double>(type: "double precision", nullable: true),
                    return_temp = table.Column<double>(type: "double precision", nullable: true),
                    volume_flow = table.Column<double>(type: "double precision", nullable: true),
                    modem_id = table.Column<Guid>(type: "uuid", nullable: true),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_readings", x => x.id);
                    table.ForeignKey(
                        name: "fk_readings_meters_meter_id",
                        column: x => x.meter_id,
                        principalTable: "meters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_readings_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_buildings_reseller_id",
                table: "buildings",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_buildings_reseller_id_site_id_name",
                table: "buildings",
                columns: new[] { "reseller_id", "site_id", "name" },
                unique: true,
                filter: "deleted_at is null")
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "ix_buildings_site_id",
                table: "buildings",
                column: "site_id");

            migrationBuilder.CreateIndex(
                name: "ix_flats_building_id_sort_key",
                table: "flats",
                columns: new[] { "building_id", "sort_key" },
                unique: true,
                filter: "deleted_at is null");

            migrationBuilder.CreateIndex(
                name: "ix_flats_reseller_id",
                table: "flats",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_flats_subscriber_no",
                table: "flats",
                column: "subscriber_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_meter_replacements_meter_id",
                table: "meter_replacements",
                column: "meter_id");

            migrationBuilder.CreateIndex(
                name: "ix_meter_replacements_reseller_id",
                table: "meter_replacements",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_meters_building_id_number",
                table: "meters",
                columns: new[] { "building_id", "number" },
                unique: true,
                filter: "deleted_at is null");

            migrationBuilder.CreateIndex(
                name: "ix_meters_flat_id",
                table: "meters",
                column: "flat_id");

            migrationBuilder.CreateIndex(
                name: "ix_meters_reseller_id",
                table: "meters",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_package_changes_reseller_id",
                table: "package_changes",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_readings_meter_id_at",
                table: "readings",
                columns: new[] { "meter_id", "at" });

            migrationBuilder.CreateIndex(
                name: "ix_readings_reseller_id",
                table: "readings",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_sites_reseller_id",
                table: "sites",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_sites_reseller_id_name",
                table: "sites",
                columns: new[] { "reseller_id", "name" },
                unique: true,
                filter: "deleted_at is null");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "meter_replacements");

            migrationBuilder.DropTable(
                name: "package_changes");

            migrationBuilder.DropTable(
                name: "readings");

            migrationBuilder.DropTable(
                name: "meters");

            migrationBuilder.DropTable(
                name: "flats");

            migrationBuilder.DropTable(
                name: "buildings");

            migrationBuilder.DropTable(
                name: "sites");

            migrationBuilder.DropColumn(
                name: "package_building_limit",
                table: "resellers");

            migrationBuilder.DropColumn(
                name: "package_ends_on",
                table: "resellers");

            migrationBuilder.DropColumn(
                name: "package_meter_limit",
                table: "resellers");

            migrationBuilder.DropColumn(
                name: "package_starts_on",
                table: "resellers");

            migrationBuilder.DropSequence(
                name: "subscriber_nos");
        }
    }
}
