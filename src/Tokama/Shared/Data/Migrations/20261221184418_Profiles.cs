using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class Profiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM interests) OR EXISTS (SELECT 1 FROM schedules) OR EXISTS (SELECT 1 FROM digests)
                       OR EXISTS (SELECT 1 FROM picks) OR EXISTS (SELECT 1 FROM feedback_events) THEN
                        RAISE EXCEPTION 'The Profiles migration expects empty digest tables';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.CreateTable(
                name: "profiles",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_profiles", x => x.id);
                    table.ForeignKey(
                        name: "fk_profiles_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_profiles_user_id",
                table: "profiles",
                column: "user_id",
                unique: true);

            migrationBuilder.Sql("INSERT INTO profiles (user_id, created_at) SELECT id, created_at FROM users;");

            migrationBuilder.DropForeignKey(
                name: "fk_digests_users_user_id",
                table: "digests");

            migrationBuilder.DropForeignKey(
                name: "fk_feedback_events_users_user_id",
                table: "feedback_events");

            migrationBuilder.DropForeignKey(
                name: "fk_interests_users_user_id",
                table: "interests");

            migrationBuilder.DropForeignKey(
                name: "fk_picks_users_user_id",
                table: "picks");

            migrationBuilder.DropForeignKey(
                name: "fk_schedules_users_user_id",
                table: "schedules");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "schedules",
                newName: "profile_id");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "picks",
                newName: "profile_id");

            migrationBuilder.RenameIndex(
                name: "ix_picks_user_id_item_id",
                table: "picks",
                newName: "ix_picks_profile_id_item_id");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "interests",
                newName: "profile_id");

            migrationBuilder.RenameIndex(
                name: "ix_interests_user_id_saved_at",
                table: "interests",
                newName: "ix_interests_profile_id_saved_at");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "feedback_events",
                newName: "profile_id");

            migrationBuilder.RenameIndex(
                name: "ix_feedback_events_user_id_created_at",
                table: "feedback_events",
                newName: "ix_feedback_events_profile_id_created_at");

            migrationBuilder.RenameColumn(
                name: "user_id",
                table: "digests",
                newName: "profile_id");

            migrationBuilder.RenameIndex(
                name: "ix_digests_user_id_started_at",
                table: "digests",
                newName: "ix_digests_profile_id_started_at");

            migrationBuilder.AddForeignKey(
                name: "fk_digests_profiles_profile_id",
                table: "digests",
                column: "profile_id",
                principalTable: "profiles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_feedback_events_profiles_profile_id",
                table: "feedback_events",
                column: "profile_id",
                principalTable: "profiles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_interests_profiles_profile_id",
                table: "interests",
                column: "profile_id",
                principalTable: "profiles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_picks_profiles_profile_id",
                table: "picks",
                column: "profile_id",
                principalTable: "profiles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_schedules_profiles_profile_id",
                table: "schedules",
                column: "profile_id",
                principalTable: "profiles",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.Sql("CREATE VIEW profile_feeds AS SELECT p.id AS profile_id, uf.feed_id FROM profiles p JOIN user_feeds uf ON uf.user_id = p.user_id;");

            migrationBuilder.RevokeFromRole(RoleGrants.Digest, "profiles", "INSERT, UPDATE, DELETE");
            migrationBuilder.RevokeFromRole(RoleGrants.Digest, "profile_feeds", "INSERT, UPDATE, DELETE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                BEGIN
                    IF EXISTS (SELECT 1 FROM interests) OR EXISTS (SELECT 1 FROM schedules) OR EXISTS (SELECT 1 FROM digests)
                       OR EXISTS (SELECT 1 FROM picks) OR EXISTS (SELECT 1 FROM feedback_events) THEN
                        RAISE EXCEPTION 'The Profiles migration expects empty digest tables';
                    END IF;
                END
                $$;
                """);

            migrationBuilder.Sql("DROP VIEW profile_feeds;");

            migrationBuilder.GrantToRole(RoleGrants.Digest, "profiles", "INSERT, UPDATE, DELETE");

            migrationBuilder.DropForeignKey(
                name: "fk_digests_profiles_profile_id",
                table: "digests");

            migrationBuilder.DropForeignKey(
                name: "fk_feedback_events_profiles_profile_id",
                table: "feedback_events");

            migrationBuilder.DropForeignKey(
                name: "fk_interests_profiles_profile_id",
                table: "interests");

            migrationBuilder.DropForeignKey(
                name: "fk_picks_profiles_profile_id",
                table: "picks");

            migrationBuilder.DropForeignKey(
                name: "fk_schedules_profiles_profile_id",
                table: "schedules");

            migrationBuilder.DropTable(
                name: "profiles");

            migrationBuilder.RenameColumn(
                name: "profile_id",
                table: "schedules",
                newName: "user_id");

            migrationBuilder.RenameColumn(
                name: "profile_id",
                table: "picks",
                newName: "user_id");

            migrationBuilder.RenameIndex(
                name: "ix_picks_profile_id_item_id",
                table: "picks",
                newName: "ix_picks_user_id_item_id");

            migrationBuilder.RenameColumn(
                name: "profile_id",
                table: "interests",
                newName: "user_id");

            migrationBuilder.RenameIndex(
                name: "ix_interests_profile_id_saved_at",
                table: "interests",
                newName: "ix_interests_user_id_saved_at");

            migrationBuilder.RenameColumn(
                name: "profile_id",
                table: "feedback_events",
                newName: "user_id");

            migrationBuilder.RenameIndex(
                name: "ix_feedback_events_profile_id_created_at",
                table: "feedback_events",
                newName: "ix_feedback_events_user_id_created_at");

            migrationBuilder.RenameColumn(
                name: "profile_id",
                table: "digests",
                newName: "user_id");

            migrationBuilder.RenameIndex(
                name: "ix_digests_profile_id_started_at",
                table: "digests",
                newName: "ix_digests_user_id_started_at");

            migrationBuilder.AddForeignKey(
                name: "fk_digests_users_user_id",
                table: "digests",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_feedback_events_users_user_id",
                table: "feedback_events",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_interests_users_user_id",
                table: "interests",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_picks_users_user_id",
                table: "picks",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_schedules_users_user_id",
                table: "schedules",
                column: "user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
