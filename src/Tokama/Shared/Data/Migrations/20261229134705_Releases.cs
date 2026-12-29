using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class Releases : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The new table starts empty: forget the last request, so that the releases are asked for right after the
            // update and not up to a day later. First, before the table is rebuilt for the dropped columns.
            migrationBuilder.Sql("UPDATE updates SET asked_at = NULL;");

            migrationBuilder.DropColumn(
                name: "latest_notes",
                table: "updates");

            migrationBuilder.DropColumn(
                name: "latest_published_at",
                table: "updates");

            migrationBuilder.AddColumn<bool>(
                name: "more_releases",
                table: "updates",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "releases",
                columns: table => new
                {
                    version = table.Column<string>(type: "TEXT", nullable: false),
                    published_at = table.Column<long>(type: "INTEGER", nullable: false),
                    notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_releases", x => x.version);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "releases");

            migrationBuilder.DropColumn(
                name: "more_releases",
                table: "updates");

            migrationBuilder.AddColumn<string>(
                name: "latest_notes",
                table: "updates",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "latest_published_at",
                table: "updates",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.UpdateData(
                table: "updates",
                keyColumn: "id",
                keyValue: (short)1,
                columns: new[] { "latest_notes", "latest_published_at" },
                values: new object[] { null, null });
        }
    }
}
