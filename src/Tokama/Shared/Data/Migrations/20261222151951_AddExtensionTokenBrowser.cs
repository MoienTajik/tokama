using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddExtensionTokenBrowser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "browser",
                table: "extension_tokens",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "system",
                table: "extension_tokens",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "browser",
                table: "extension_tokens");

            migrationBuilder.DropColumn(
                name: "system",
                table: "extension_tokens");
        }
    }
}
