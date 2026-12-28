using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class ServiceRoleRestrictions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            const string all = "SELECT, INSERT, UPDATE, DELETE";
            migrationBuilder.RevokeFromRole(RoleGrants.Web, RoleGrants.HistoryTable, all);
            migrationBuilder.RevokeFromRole(RoleGrants.Digest, RoleGrants.HistoryTable, all);
            migrationBuilder.RevokeFromRole(RoleGrants.Digest, "data_protection_keys", all);
            migrationBuilder.RevokeFromRole(RoleGrants.Digest, "external_logins", all);
            migrationBuilder.RevokeFromRole(RoleGrants.Digest, "users", "INSERT, UPDATE, DELETE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            const string all = "SELECT, INSERT, UPDATE, DELETE";
            migrationBuilder.GrantToRole(RoleGrants.Digest, "users", "INSERT, UPDATE, DELETE");
            migrationBuilder.GrantToRole(RoleGrants.Digest, "external_logins", all);
            migrationBuilder.GrantToRole(RoleGrants.Digest, "data_protection_keys", all);
            migrationBuilder.GrantToRole(RoleGrants.Digest, RoleGrants.HistoryTable, all);
            migrationBuilder.GrantToRole(RoleGrants.Web, RoleGrants.HistoryTable, all);
        }
    }
}
