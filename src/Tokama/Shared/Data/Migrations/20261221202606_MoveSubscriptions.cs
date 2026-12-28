using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class MoveSubscriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The fetcher cannot read or write subscriptions. After a permanent redirect it may only move one feed's
            // followers to another feed, through this function, which never returns a user id. SECURITY DEFINER with a
            // fixed search_path; the guard keeps move(1, 1) from deleting every follower of feed 1.
            migrationBuilder.Sql("""
                CREATE FUNCTION move_subscriptions(from_feed_id bigint, to_feed_id bigint) RETURNS void
                LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp
                AS $$
                    INSERT INTO public.subscriptions (user_id, feed_id, created_at)
                    SELECT s.user_id, to_feed_id, s.created_at FROM public.subscriptions s
                    WHERE s.feed_id = from_feed_id AND from_feed_id <> to_feed_id
                    ON CONFLICT (user_id, feed_id) DO NOTHING;
                    DELETE FROM public.subscriptions WHERE feed_id = from_feed_id AND from_feed_id <> to_feed_id;
                $$;
                """);
            migrationBuilder.GrantExecute(RoleGrants.Fetcher, "move_subscriptions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION move_subscriptions(bigint, bigint);");
        }
    }
}
