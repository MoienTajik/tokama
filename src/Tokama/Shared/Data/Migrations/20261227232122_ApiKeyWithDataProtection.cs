using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class ApiKeyWithDataProtection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Sealed to the RSA pair that goes: no stored key can be read. Each is entered again.
            migrationBuilder.Sql("DELETE FROM api_keys");

            migrationBuilder.DropColumn(
                name: "key_version",
                table: "api_keys");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "key_version",
                table: "api_keys",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }
    }
}
