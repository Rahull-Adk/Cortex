using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cortex.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddProductCatalogIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "catalog_integrations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    source_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    base_url = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    products_path = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    product_detail_path = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: true),
                    authentication_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    encrypted_credentials = table.Column<string>(type: "text", nullable: true),
                    configuration = table.Column<string>(type: "jsonb", nullable: false),
                    sync_interval_minutes = table.Column<int>(type: "integer", nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<Guid>(type: "uuid", nullable: false),
                    last_successful_sync_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    next_sync_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_integrations", x => x.id);
                    table.ForeignKey(
                        name: "FK_catalog_integrations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "catalog_products",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    integration_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    category = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    brand = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    price = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: true),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    image_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    product_url = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    stock_quantity = table.Column<int>(type: "integer", nullable: true),
                    is_available = table.Column<bool>(type: "boolean", nullable: true),
                    attributes = table.Column<string>(type: "jsonb", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    last_synced_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_products", x => x.id);
                    table.ForeignKey(
                        name: "FK_catalog_products_catalog_integrations_integration_id",
                        column: x => x.integration_id,
                        principalTable: "catalog_integrations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "catalog_sync_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    integration_id = table.Column<Guid>(type: "uuid", nullable: false),
                    configuration_version = table.Column<Guid>(type: "uuid", nullable: false),
                    trigger = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    queued_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    imported = table.Column<int>(type: "integer", nullable: false),
                    updated = table.Column<int>(type: "integer", nullable: false),
                    deactivated = table.Column<int>(type: "integer", nullable: false),
                    rejected = table.Column<int>(type: "integer", nullable: false),
                    error_summary = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    lease_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_sync_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_catalog_sync_runs_catalog_integrations_integration_id",
                        column: x => x.integration_id,
                        principalTable: "catalog_integrations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "catalog_product_variants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    external_id = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    sku = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    price = table.Column<decimal>(type: "numeric(19,4)", precision: 19, scale: 4, nullable: false),
                    currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    stock_quantity = table.Column<int>(type: "integer", nullable: true),
                    is_available = table.Column<bool>(type: "boolean", nullable: true),
                    attributes = table.Column<string>(type: "jsonb", nullable: false),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    last_synced_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_product_variants", x => x.id);
                    table.ForeignKey(
                        name: "FK_catalog_product_variants_catalog_products_product_id",
                        column: x => x.product_id,
                        principalTable: "catalog_products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_integrations_next_sync_at",
                table: "catalog_integrations",
                column: "next_sync_at",
                filter: "is_enabled");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_integrations_organization_id",
                table: "catalog_integrations",
                column: "organization_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_catalog_product_variants_product_id_external_id",
                table: "catalog_product_variants",
                columns: new[] { "product_id", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_catalog_products_integration_id_external_id",
                table: "catalog_products",
                columns: new[] { "integration_id", "external_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_catalog_products_integration_id_name_id",
                table: "catalog_products",
                columns: new[] { "integration_id", "name", "id" },
                filter: "is_active");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_sync_runs_integration_id",
                table: "catalog_sync_runs",
                column: "integration_id",
                unique: true,
                filter: "status IN ('Pending', 'Running')");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_sync_runs_integration_id_queued_at",
                table: "catalog_sync_runs",
                columns: new[] { "integration_id", "queued_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "catalog_product_variants");

            migrationBuilder.DropTable(
                name: "catalog_sync_runs");

            migrationBuilder.DropTable(
                name: "catalog_products");

            migrationBuilder.DropTable(
                name: "catalog_integrations");
        }
    }
}
