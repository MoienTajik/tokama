using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class SessionStamp : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A password without a stamp fails the check below, and a code holds a value that no longer exists. Only a
            // development database can have either: its owner chooses the password again and connects the extension again.
            migrationBuilder.Sql("UPDATE account SET password_hash = NULL; DELETE FROM extension_tokens;");

            migrationBuilder.DropColumn(
                name: "session_version",
                table: "users");

            migrationBuilder.DropColumn(
                name: "session_version",
                table: "extension_tokens");

            migrationBuilder.AddColumn<string>(
                name: "session_stamp",
                table: "extension_tokens",
                type: "text",
                nullable: false);

            migrationBuilder.AddColumn<string>(
                name: "session_stamp",
                table: "account",
                type: "text",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "account",
                keyColumn: "id",
                keyValue: (short)1,
                column: "session_stamp",
                value: null);

            migrationBuilder.AddCheckConstraint(
                name: "ck_account_stamp_with_password",
                table: "account",
                sql: "(password_hash IS NULL) = (session_stamp IS NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_account_stamp_with_password",
                table: "account");

            migrationBuilder.DropColumn(
                name: "session_stamp",
                table: "extension_tokens");

            migrationBuilder.DropColumn(
                name: "session_stamp",
                table: "account");

            migrationBuilder.AddColumn<int>(
                name: "session_version",
                table: "users",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "session_version",
                table: "extension_tokens",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
