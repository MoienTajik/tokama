using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUpdates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "updates",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    running_version = table.Column<string>(type: "text", nullable: true),
                    previous_version = table.Column<string>(type: "text", nullable: true),
                    check_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    asked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    answered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    latest_version = table.Column<string>(type: "text", nullable: true),
                    latest_published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    latest_notes = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_updates", x => x.id);
                    table.CheckConstraint("ck_updates_one_row", "id = 1");
                });

            migrationBuilder.InsertData(
                table: "updates",
                columns: new[] { "id", "answered_at", "asked_at", "check_enabled", "failed_at", "latest_notes", "latest_published_at", "latest_version", "previous_version", "running_version" },
                values: new object[] { (short)1, null, null, true, null, null, null, null, null, null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "updates");
        }
    }
}
