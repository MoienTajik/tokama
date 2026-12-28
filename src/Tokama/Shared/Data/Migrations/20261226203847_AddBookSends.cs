using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBookSends : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "kindle_address",
                table: "book_settings",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "kindle_sender",
                table: "book_settings",
                type: "text",
                nullable: false,
                defaultValueSql: "'book-' || substr(md5(gen_random_uuid()::text), 1, 10) || '@notify.tokama.example'");

            migrationBuilder.CreateTable(
                name: "book_sends",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    book_id = table.Column<long>(type: "bigint", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    to_address = table.Column<string>(type: "text", nullable: true),
                    from_address = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    locked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    provider_id = table.Column<string>(type: "text", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_book_sends", x => x.id);
                    table.ForeignKey(
                        name: "fk_book_sends_books_book_id",
                        column: x => x.book_id,
                        principalTable: "books",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_book_sends_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_book_settings_kindle_sender",
                table: "book_settings",
                column: "kindle_sender",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_automatic",
                table: "book_sends",
                column: "book_id",
                unique: true,
                filter: "kind = 'book'");

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_book_id",
                table: "book_sends",
                column: "book_id");

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_next_attempt_at",
                table: "book_sends",
                column: "next_attempt_at",
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_user_id_created_at",
                table: "book_sends",
                columns: new[] { "user_id", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "book_sends");

            migrationBuilder.DropIndex(
                name: "ix_book_settings_kindle_sender",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "kindle_address",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "kindle_sender",
                table: "book_settings");
        }
    }
}
