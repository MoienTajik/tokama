using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class OnePersonSaves : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Two readers could save one address. No installation of this branch is kept, so the saves go, and their texts
            // and notes with them.
            migrationBuilder.Sql("DELETE FROM saves;");

            migrationBuilder.DropForeignKey(
                name: "fk_extension_tokens_users_user_id",
                table: "extension_tokens");

            migrationBuilder.DropForeignKey(
                name: "fk_saves_users_user_id",
                table: "saves");

            migrationBuilder.DropIndex(
                name: "ix_saves_user_id_canonical_url",
                table: "saves");

            migrationBuilder.DropIndex(
                name: "ix_saves_user_id_saved_at",
                table: "saves");

            migrationBuilder.DropIndex(
                name: "ix_extension_tokens_user_id",
                table: "extension_tokens");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "saves");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "extension_tokens");

            migrationBuilder.CreateIndex(
                name: "ix_saves_canonical_url",
                table: "saves",
                column: "canonical_url",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_saves_saved_at",
                table: "saves",
                column: "saved_at",
                descending: new bool[0]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("The user of each save and each code is gone.");
    }
}
