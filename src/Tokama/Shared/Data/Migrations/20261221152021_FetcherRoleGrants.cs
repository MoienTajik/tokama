using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class FetcherRoleGrants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.GrantToFetcher("feeds", "SELECT, UPDATE");
            migrationBuilder.GrantToFetcher("items", "SELECT, INSERT");
            migrationBuilder.GrantToFetcher("active_feeds", "SELECT");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RevokeFromFetcher("active_feeds", "SELECT");
            migrationBuilder.RevokeFromFetcher("items", "SELECT, INSERT");
            migrationBuilder.RevokeFromFetcher("feeds", "SELECT, UPDATE");
        }
    }
}
