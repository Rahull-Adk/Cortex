using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cortex.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCatalogRecommendationIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "catalog_recommendation_indexes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    integration_id = table.Column<Guid>(type: "uuid", nullable: false),
                    configuration_version = table.Column<Guid>(type: "uuid", nullable: false),
                    ready = table.Column<bool>(type: "boolean", nullable: false),
                    retired = table.Column<bool>(type: "boolean", nullable: false),
                    retry_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    lease_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_catalog_recommendation_indexes", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_catalog_recommendation_indexes_integration_id",
                table: "catalog_recommendation_indexes",
                column: "integration_id",
                unique: true,
                filter: "ready AND NOT retired");

            migrationBuilder.CreateIndex(
                name: "IX_catalog_recommendation_indexes_retry_at",
                table: "catalog_recommendation_indexes",
                column: "retry_at");

            migrationBuilder.Sql("""
                INSERT INTO catalog_recommendation_indexes
                    (id, organization_id, integration_id, configuration_version, ready, retired, retry_at)
                SELECT gen_random_uuid(), organization_id, id, version, false, false, now()
                FROM catalog_integrations
                WHERE is_enabled AND last_successful_sync_at >= updated_at
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "catalog_recommendation_indexes");
        }
    }
}
