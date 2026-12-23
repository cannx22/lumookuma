using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lumo.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class Donemler : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "extra_costs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    amount = table.Column<decimal>(type: "numeric", nullable: false),
                    sharing = table.Column<int>(type: "integer", nullable: false),
                    is_recurring = table.Column<bool>(type: "boolean", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    flat_ids = table.Column<List<Guid>>(type: "uuid[]", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_extra_costs", x => x.id);
                    table.ForeignKey(
                        name: "fk_extra_costs_buildings_building_id",
                        column: x => x.building_id,
                        principalTable: "buildings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_extra_costs_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "terms",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_id = table.Column<Guid>(type: "uuid", nullable: false),
                    building_name = table.Column<string>(type: "text", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: true),
                    site_name = table.Column<string>(type: "text", nullable: true),
                    group_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<int>(type: "integer", nullable: false),
                    gas_price_type = table.Column<int>(type: "integer", nullable: false),
                    starts_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ends_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    bill_date = table.Column<DateOnly>(type: "date", nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: true),
                    parameters_lower_calorific_value = table.Column<int>(type: "integer", nullable: false),
                    parameters_water_temperature = table.Column<int>(type: "integer", nullable: false),
                    parameters_gas_unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    parameters_gas_invoice_amount = table.Column<decimal>(type: "numeric", nullable: false),
                    parameters_water_unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    parameters_service_fee = table.Column<decimal>(type: "numeric", nullable: false),
                    parameters_manipulation_rate = table.Column<int>(type: "integer", nullable: false),
                    parameters_shared_rate = table.Column<int>(type: "integer", nullable: false),
                    summary_water_heating_cost = table.Column<decimal>(type: "numeric", nullable: false),
                    summary_water_heating_cost_per_m3 = table.Column<decimal>(type: "numeric", nullable: false),
                    summary_heating_cost = table.Column<decimal>(type: "numeric", nullable: false),
                    summary_heating_cost_per_m2 = table.Column<decimal>(type: "numeric", nullable: false),
                    summary_heating_unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    summary_shared_gas_cost = table.Column<decimal>(type: "numeric", nullable: false),
                    summary_shared_water_cost_per_m2 = table.Column<decimal>(type: "numeric", nullable: false),
                    summary_hot_water_usage = table.Column<double>(type: "double precision", nullable: false),
                    summary_hot_water_city_cost = table.Column<decimal>(type: "numeric", nullable: false),
                    summary_average_usage_per_m2 = table.Column<double>(type: "double precision", nullable: false),
                    summary_invoiced_gas_usage = table.Column<double>(type: "double precision", nullable: false),
                    summary_invoiced_floor_area = table.Column<float>(type: "real", nullable: false),
                    gas_unit_price = table.Column<decimal>(type: "numeric", nullable: false),
                    invoice_total = table.Column<decimal>(type: "numeric", nullable: false),
                    uninvoiced_extra_costs = table.Column<decimal>(type: "numeric", nullable: false),
                    undistributed_exemptions = table.Column<decimal>(type: "numeric", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    reminder = table.Column<string>(type: "text", nullable: true),
                    extra_costs = table.Column<string>(type: "jsonb", nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    approved_by = table.Column<Guid>(type: "uuid", nullable: true),
                    deleted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    search_text = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_terms", x => x.id);
                    table.ForeignKey(
                        name: "fk_terms_buildings_building_id",
                        column: x => x.building_id,
                        principalTable: "buildings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_terms_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "term_invoices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    term_id = table.Column<Guid>(type: "uuid", nullable: false),
                    flat_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subscriber_no = table.Column<int>(type: "integer", nullable: false),
                    flat_number = table.Column<string>(type: "text", nullable: false),
                    sort_key = table.Column<string>(type: "text", nullable: false),
                    flat_type = table.Column<int>(type: "integer", nullable: false),
                    floor_area = table.Column<float>(type: "real", nullable: false),
                    occupant_name = table.Column<string>(type: "text", nullable: true),
                    phone = table.Column<string>(type: "text", nullable: true),
                    email = table.Column<string>(type: "text", nullable: true),
                    total = table.Column<decimal>(type: "numeric", nullable: false),
                    detail = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_term_invoices", x => x.id);
                    table.ForeignKey(
                        name: "fk_term_invoices_flats_flat_id",
                        column: x => x.flat_id,
                        principalTable: "flats",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_term_invoices_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_term_invoices_terms_term_id",
                        column: x => x.term_id,
                        principalTable: "terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "term_meters",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    reseller_id = table.Column<Guid>(type: "uuid", nullable: false),
                    term_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meter_id = table.Column<Guid>(type: "uuid", nullable: false),
                    flat_id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<int>(type: "integer", nullable: false),
                    first_index = table.Column<double>(type: "double precision", nullable: true),
                    last_index = table.Column<double>(type: "double precision", nullable: true),
                    carried_usage = table.Column<double>(type: "double precision", nullable: false),
                    first_reading_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    last_reading_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    is_defective = table.Column<bool>(type: "boolean", nullable: false),
                    sharing = table.Column<int>(type: "integer", nullable: false),
                    manipulation_rate = table.Column<int>(type: "integer", nullable: true),
                    is_exempt = table.Column<bool>(type: "boolean", nullable: false),
                    exempt_amount = table.Column<decimal>(type: "numeric", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_term_meters", x => x.id);
                    table.ForeignKey(
                        name: "fk_term_meters_meters_meter_id",
                        column: x => x.meter_id,
                        principalTable: "meters",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_term_meters_resellers_reseller_id",
                        column: x => x.reseller_id,
                        principalTable: "resellers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_term_meters_terms_term_id",
                        column: x => x.term_id,
                        principalTable: "terms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_extra_costs_building_id",
                table: "extra_costs",
                column: "building_id");

            migrationBuilder.CreateIndex(
                name: "ix_extra_costs_reseller_id",
                table: "extra_costs",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_term_invoices_flat_id",
                table: "term_invoices",
                column: "flat_id");

            migrationBuilder.CreateIndex(
                name: "ix_term_invoices_reseller_id",
                table: "term_invoices",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_term_invoices_term_id",
                table: "term_invoices",
                column: "term_id");

            migrationBuilder.CreateIndex(
                name: "ix_term_meters_meter_id",
                table: "term_meters",
                column: "meter_id");

            migrationBuilder.CreateIndex(
                name: "ix_term_meters_reseller_id",
                table: "term_meters",
                column: "reseller_id");

            migrationBuilder.CreateIndex(
                name: "ix_term_meters_term_id",
                table: "term_meters",
                column: "term_id");

            migrationBuilder.CreateIndex(
                name: "ix_terms_building_id_created_at",
                table: "terms",
                columns: new[] { "building_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_terms_pending",
                table: "terms",
                column: "building_id",
                unique: true,
                filter: "approved_at is null and deleted_at is null");

            migrationBuilder.CreateIndex(
                name: "ix_terms_reseller_id",
                table: "terms",
                column: "reseller_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "extra_costs");

            migrationBuilder.DropTable(
                name: "term_invoices");

            migrationBuilder.DropTable(
                name: "term_meters");

            migrationBuilder.DropTable(
                name: "terms");
        }
    }
}
