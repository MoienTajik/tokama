using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddItemPages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "item_pages",
                columns: table => new
                {
                    item_id = table.Column<long>(type: "bigint", nullable: false),
                    feed_id = table.Column<long>(type: "bigint", nullable: false),
                    due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    state = table.Column<string>(type: "text", nullable: true),
                    text = table.Column<string>(type: "text", nullable: true),
                    checked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item_pages", x => x.item_id);
                    table.ForeignKey(
                        name: "fk_item_pages_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_item_pages_due_at_item_id",
                table: "item_pages",
                columns: new[] { "due_at", "item_id" },
                filter: "checked_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_item_pages_feed_id_checked_at",
                table: "item_pages",
                columns: new[] { "feed_id", "checked_at" });

            // The fetcher owns the table; web and digest have nothing to do with it yet.
            // Deletion needs no right: a page goes with its item by the cascade, which runs with the owner's rights.
            migrationBuilder.GrantToFetcher("item_pages", "SELECT, INSERT, UPDATE");
            migrationBuilder.RevokeFromRole(RoleGrants.Web, "item_pages", "SELECT, INSERT, UPDATE, DELETE");
            migrationBuilder.RevokeFromRole(RoleGrants.Digest, "item_pages", "SELECT, INSERT, UPDATE, DELETE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "item_pages");
        }
    }
}
