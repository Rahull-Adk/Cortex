using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cortex.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddIngestionQueueFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "chunk_count",
                table: "documents",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "queued_at",
                table: "documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_documents_awaiting_queue",
                table: "documents",
                columns: new[] { "status", "queued_at" },
                filter: "status = 'Pending' AND queued_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_documents_awaiting_queue",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "chunk_count",
                table: "documents");

            migrationBuilder.DropColumn(
                name: "queued_at",
                table: "documents");
        }
    }
}
