using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cortex.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentChunks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS vector;");

            migrationBuilder.Sql(
                """
                CREATE TABLE document_chunks (
                    id uuid PRIMARY KEY,
                    document_id uuid NOT NULL REFERENCES documents (id) ON DELETE CASCADE,
                    organization_id uuid NOT NULL REFERENCES organizations (id) ON DELETE CASCADE,
                    chunk_index integer NOT NULL,
                    content text NOT NULL,
                    context text NULL,
                    embedding vector NULL,
                    token_count integer NULL,
                    metadata jsonb NOT NULL DEFAULT '{}'::jsonb,
                    created_at timestamp with time zone NOT NULL DEFAULT now(),
                    CONSTRAINT "UX_document_chunks_document_id_chunk_index" UNIQUE (document_id, chunk_index)
                );
                """);

            migrationBuilder.Sql(
                """CREATE INDEX "IX_document_chunks_organization_id" ON document_chunks (organization_id);""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TABLE IF EXISTS document_chunks;");
        }
    }
}
