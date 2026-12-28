using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class KeepFollowedFeeds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_subscriptions_feeds_feed_id",
                table: "subscriptions");

            migrationBuilder.AddForeignKey(
                name: "fk_subscriptions_feeds_feed_id",
                table: "subscriptions",
                column: "feed_id",
                principalTable: "feeds",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_subscriptions_feeds_feed_id",
                table: "subscriptions");

            migrationBuilder.AddForeignKey(
                name: "fk_subscriptions_feeds_feed_id",
                table: "subscriptions",
                column: "feed_id",
                principalTable: "feeds",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
