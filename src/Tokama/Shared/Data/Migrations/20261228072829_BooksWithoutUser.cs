using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class BooksWithoutUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Two users may have had settings, a book for one day or one excluded piece. The rows go before the new keys;
            // the pieces of a book and its emails go with it, and the sends would have no owner.
            migrationBuilder.Sql("DELETE FROM book_sends; DELETE FROM books; DELETE FROM book_exclusions; DELETE FROM book_settings;");

            migrationBuilder.DropForeignKey(
                name: "fk_book_exclusions_users_user_id",
                table: "book_exclusions");

            migrationBuilder.DropForeignKey(
                name: "fk_book_sends_users_user_id",
                table: "book_sends");

            migrationBuilder.DropForeignKey(
                name: "fk_book_settings_users_user_id",
                table: "book_settings");

            migrationBuilder.DropForeignKey(
                name: "fk_books_users_user_id",
                table: "books");

            migrationBuilder.DropIndex(
                name: "ix_books_user_id_book_date",
                table: "books");

            migrationBuilder.DropPrimaryKey(
                name: "pk_book_settings",
                table: "book_settings");

            migrationBuilder.DropIndex(
                name: "ix_book_sends_user_id_created_at",
                table: "book_sends");

            migrationBuilder.DropPrimaryKey(
                name: "pk_book_exclusions",
                table: "book_exclusions");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "books");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "book_sends");

            migrationBuilder.DropColumn(
                name: "user_id",
                table: "book_exclusions");

            migrationBuilder.AddColumn<short>(
                name: "id",
                table: "book_settings",
                type: "smallint",
                nullable: false,
                defaultValue: (short)0);

            migrationBuilder.AddPrimaryKey(
                name: "pk_book_settings",
                table: "book_settings",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_book_exclusions",
                table: "book_exclusions",
                columns: new[] { "kind", "source_id" });

            migrationBuilder.CreateIndex(
                name: "ix_books_book_date",
                table: "books",
                column: "book_date",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_book_settings_one_row",
                table: "book_settings",
                sql: "id = 1");

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_created_at",
                table: "book_sends",
                column: "created_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("The user of each book, send and setting is gone.");
    }
}
