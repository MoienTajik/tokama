using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class InterestsOfOnePerson : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Two profiles may have answered about one topic, and the topic is the key now.
            migrationBuilder.Sql("DELETE FROM interest_answers");

            migrationBuilder.DropForeignKey(
                name: "fk_interest_answers_profiles_profile_id",
                table: "interest_answers");

            migrationBuilder.DropForeignKey(
                name: "fk_interests_profiles_profile_id",
                table: "interests");

            migrationBuilder.DropIndex(
                name: "ix_interests_profile_id_saved_at",
                table: "interests");

            migrationBuilder.DropPrimaryKey(
                name: "pk_interest_answers",
                table: "interest_answers");

            migrationBuilder.DropColumn(
                name: "profile_id",
                table: "interests");

            migrationBuilder.DropColumn(
                name: "profile_id",
                table: "interest_answers");

            migrationBuilder.AddPrimaryKey(
                name: "pk_interest_answers",
                table: "interest_answers",
                column: "topic");

            migrationBuilder.CreateIndex(
                name: "ix_interests_saved_at",
                table: "interests",
                column: "saved_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new System.NotSupportedException("The profile of a row is gone for good.");
    }
}
