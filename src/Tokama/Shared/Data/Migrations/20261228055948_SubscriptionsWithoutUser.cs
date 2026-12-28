using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class SubscriptionsWithoutUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // By hand, and again after a new scaffold: EF knows nothing of the views, and they read user_id. Their
            // grants go with them. Two users may have followed one feed, so the rows go before the new key.
            migrationBuilder.Sql("""
                DROP VIEW profile_feeds;
                DROP VIEW active_feeds;
                DROP VIEW user_feeds;
                DELETE FROM subscriptions;
                """);

            migrationBuilder.DropForeignKey(
                name: "fk_subscriptions_users_user_id",
                table: "subscriptions");

            migrationBuilder.DropPrimaryKey(
                name: "pk_subscriptions",
                table: "subscriptions");

            migrationBuilder.DropIndex(
                name: "ix_subscriptions_feed_id",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "subscriptions");

            migrationBuilder.AddPrimaryKey(
                name: "pk_subscriptions",
                table: "subscriptions",
                column: "feed_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("The user of each subscription is gone.");
    }
}
