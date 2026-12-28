using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <summary>The fetcher moves the followers of a moved feed itself now: <c>Features/Fetching/FeedStore</c>.</summary>
    public partial class DropMoveSubscriptions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP FUNCTION move_subscriptions(bigint, bigint);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
                REVOKE EXECUTE ON FUNCTION move_subscriptions(bigint, bigint) FROM PUBLIC;
                """);
            migrationBuilder.GrantExecute(RoleGrants.Fetcher, "move_subscriptions");
        }
    }
}
