using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class MailAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_notification_settings_unsubscribe_token",
                table: "notification_settings");

            migrationBuilder.DropIndex(
                name: "ix_book_settings_kindle_sender",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "provider_id",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "unsubscribe_token",
                table: "notification_settings");

            migrationBuilder.DropColumn(
                name: "kindle_sender",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "from_address",
                table: "book_sends");

            migrationBuilder.DropColumn(
                name: "provider_id",
                table: "book_sends");

            migrationBuilder.CreateTable(
                name: "mail_account",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    host = table.Column<string>(type: "text", nullable: false),
                    port = table.Column<int>(type: "integer", nullable: false),
                    security = table.Column<string>(type: "text", nullable: false),
                    user_name = table.Column<string>(type: "text", nullable: true),
                    password = table.Column<byte[]>(type: "bytea", nullable: true),
                    from_address = table.Column<string>(type: "text", nullable: false),
                    to_address = table.Column<string>(type: "text", nullable: false),
                    site_address = table.Column<string>(type: "text", nullable: false),
                    message_tag = table.Column<string>(type: "text", nullable: false),
                    connected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mail_account", x => x.id);
                    table.CheckConstraint("ck_mail_account_one_row", "id = 1");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "mail_account");

            migrationBuilder.AddColumn<string>(
                name: "provider_id",
                table: "notifications",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "unsubscribe_token",
                table: "notification_settings",
                type: "text",
                nullable: false,
                defaultValueSql: "md5(gen_random_uuid()::text)");

            migrationBuilder.AddColumn<string>(
                name: "kindle_sender",
                table: "book_settings",
                type: "text",
                nullable: false,
                defaultValueSql: "'book-' || substr(md5(gen_random_uuid()::text), 1, 10) || '@notify.tokama.example'");

            migrationBuilder.AddColumn<string>(
                name: "from_address",
                table: "book_sends",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "provider_id",
                table: "book_sends",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_notification_settings_unsubscribe_token",
                table: "notification_settings",
                column: "unsubscribe_token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_book_settings_kindle_sender",
                table: "book_settings",
                column: "kindle_sender",
                unique: true);
        }
    }
}
