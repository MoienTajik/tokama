using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBookEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<long>(
                name: "digest_id",
                table: "notifications",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<long>(
                name: "book_id",
                table: "notifications",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_book_id",
                table: "notifications",
                column: "book_id");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_kind_book_id",
                table: "notifications",
                columns: new[] { "kind", "book_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_notifications_digest_or_book",
                table: "notifications",
                sql: "num_nonnulls(digest_id, book_id) = 1");

            migrationBuilder.AddForeignKey(
                name: "fk_notifications_books_book_id",
                table: "notifications",
                column: "book_id",
                principalTable: "books",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A book email has no digest, and digest_id becomes required again.
            migrationBuilder.Sql("DELETE FROM notifications WHERE digest_id IS NULL;");

            migrationBuilder.DropForeignKey(
                name: "fk_notifications_books_book_id",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "ix_notifications_book_id",
                table: "notifications");

            migrationBuilder.DropIndex(
                name: "ix_notifications_kind_book_id",
                table: "notifications");

            migrationBuilder.DropCheckConstraint(
                name: "ck_notifications_digest_or_book",
                table: "notifications");

            migrationBuilder.DropColumn(
                name: "book_id",
                table: "notifications");

            migrationBuilder.AlterColumn<long>(
                name: "digest_id",
                table: "notifications",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
        }
    }
}
