using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class EmailWithoutUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Two users may each have had a choice, and there is one row now. No email is queued: each one hangs on a digest
            // or a book, and the two migrations before this one removed all of those.
            migrationBuilder.Sql("DELETE FROM notification_settings;");

            migrationBuilder.DropForeignKey(
                name: "fk_notification_settings_users_user_id",
                table: "notification_settings");

            migrationBuilder.DropForeignKey(
                name: "fk_notifications_users_user_id",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "ix_notifications_user_id",
                table: "notifications");

            migrationBuilder.DropPrimaryKey(
                name: "pk_notification_settings",
                table: "notification_settings");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "notification_settings");

            migrationBuilder.AddColumn<short>(
                name: "id",
                table: "notification_settings",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.AddPrimaryKey(
                name: "pk_notification_settings",
                table: "notification_settings",
                column: "id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_notification_settings_one_row",
                table: "notification_settings",
                sql: "id = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("The user of each email and of the email choice is gone.");
    }
}
