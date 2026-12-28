using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBookWriting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_books_user_id_book_date",
                table: "books");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "due_at",
                table: "books",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<List<DateTimeOffset>>(
                name: "asked_at",
                table: "book_settings",
                type: "timestamp with time zone[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.AddColumn<DateOnly>(
                name: "last_book_day",
                table: "book_settings",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_skipped_at",
                table: "book_settings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "retrying",
                table: "book_settings",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<List<DateTimeOffset>>(
                name: "run_starts",
                table: "book_settings",
                type: "timestamp with time zone[]",
                nullable: false,
                defaultValueSql: "'{}'");

            migrationBuilder.CreateIndex(
                name: "ix_books_user_id_book_date",
                table: "books",
                columns: new[] { "user_id", "book_date" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_books_user_id_book_date",
                table: "books");

            migrationBuilder.DropColumn(
                name: "due_at",
                table: "books");

            migrationBuilder.DropColumn(
                name: "asked_at",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "last_book_day",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "last_skipped_at",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "retrying",
                table: "book_settings");

            migrationBuilder.DropColumn(
                name: "run_starts",
                table: "book_settings");

            migrationBuilder.CreateIndex(
                name: "ix_books_user_id_book_date",
                table: "books",
                columns: new[] { "user_id", "book_date" });
        }
    }
}
