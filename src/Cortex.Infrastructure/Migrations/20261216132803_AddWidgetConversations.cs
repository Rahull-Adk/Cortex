using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cortex.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddWidgetConversations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "widget_visitors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    widget_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "text", nullable: false),
                    origin = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    lease_id = table.Column<Guid>(type: "uuid", nullable: true),
                    lease_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_widget_visitors", x => x.id);
                    table.ForeignKey(
                        name: "FK_widget_visitors_widgets_widget_id",
                        column: x => x.widget_id,
                        principalTable: "widgets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "widget_conversations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    visitor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_widget_conversations", x => x.id);
                    table.ForeignKey(
                        name: "FK_widget_conversations_widget_visitors_visitor_id",
                        column: x => x.visitor_id,
                        principalTable: "widget_visitors",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "widget_messages",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "text", nullable: false),
                    content = table.Column<string>(type: "text", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_widget_messages", x => x.id);
                    table.ForeignKey(
                        name: "FK_widget_messages_widget_conversations_conversation_id",
                        column: x => x.conversation_id,
                        principalTable: "widget_conversations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_widget_conversations_updated_at",
                table: "widget_conversations",
                column: "updated_at");

            migrationBuilder.CreateIndex(
                name: "IX_widget_conversations_visitor_id_updated_at_id",
                table: "widget_conversations",
                columns: new[] { "visitor_id", "updated_at", "id" });

            migrationBuilder.CreateIndex(
                name: "IX_widget_messages_conversation_id_sequence",
                table: "widget_messages",
                columns: new[] { "conversation_id", "sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_widget_messages_request_id_conversation_id_role",
                table: "widget_messages",
                columns: new[] { "request_id", "conversation_id", "role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_widget_visitors_last_seen_at",
                table: "widget_visitors",
                column: "last_seen_at");

            migrationBuilder.CreateIndex(
                name: "IX_widget_visitors_token_hash",
                table: "widget_visitors",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_widget_visitors_widget_id",
                table: "widget_visitors",
                column: "widget_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "widget_messages");

            migrationBuilder.DropTable(
                name: "widget_conversations");

            migrationBuilder.DropTable(
                name: "widget_visitors");
        }
    }
}
