using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFeedIcons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "feed_icons",
                columns: table => new
                {
                    feed_id = table.Column<long>(type: "bigint", nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: true),
                    format = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    next_check_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_feed_icons", x => x.feed_id);
                    table.ForeignKey(
                        name: "fk_feed_icons_feeds_feed_id",
                        column: x => x.feed_id,
                        principalTable: "feeds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            // The fetcher owns the table and web only reads it. Deletion needs no right for digest: a feed's row goes
            // by the cascade, which runs with the table owner's rights.
            migrationBuilder.GrantToFetcher("feed_icons", "SELECT, INSERT, UPDATE");
            migrationBuilder.RevokeFromRole(RoleGrants.Web, "feed_icons", "INSERT, UPDATE, DELETE");
            migrationBuilder.RevokeFromRole(RoleGrants.Digest, "feed_icons", "SELECT, INSERT, UPDATE, DELETE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "feed_icons");
        }
    }
}
