using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class StarterTagsFromFile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The views and the function first: they read the tables dropped below. Replaced, never dropped: profile_feeds
            // depends on user_feeds, and the fetcher's grants on active_feeds and on the function stay.
            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW user_feeds AS SELECT user_id, feed_id FROM subscriptions;
                CREATE OR REPLACE VIEW active_feeds AS SELECT DISTINCT feed_id FROM subscriptions;

                CREATE OR REPLACE FUNCTION move_subscriptions(from_feed_id bigint, to_feed_id bigint) RETURNS void
                LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp
                AS $$
                    INSERT INTO public.subscriptions (user_id, feed_id, created_at)
                    SELECT s.user_id, to_feed_id, s.created_at FROM public.subscriptions s
                    WHERE s.feed_id = from_feed_id AND from_feed_id <> to_feed_id
                    ON CONFLICT (user_id, feed_id) DO NOTHING;
                    DELETE FROM public.subscriptions WHERE feed_id = from_feed_id AND from_feed_id <> to_feed_id;
                $$;
                """);

            migrationBuilder.DropTable(
                name: "muted_feeds");

            migrationBuilder.DropTable(
                name: "tag_changes");

            migrationBuilder.DropTable(
                name: "tag_feeds");

            migrationBuilder.DropTable(
                name: "user_tags");

            migrationBuilder.DropTable(
                name: "tags");

            migrationBuilder.CreateTable(
                name: "chosen_tags",
                columns: table => new
                {
                    key = table.Column<string>(type: "text", nullable: false),
                    feeds = table.Column<string[]>(type: "text[]", nullable: false),
                    chosen_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chosen_tags", x => x.key);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chosen_tags");

            migrationBuilder.CreateTable(
                name: "muted_feeds",
                columns: table => new
                {
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    feed_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_muted_feeds", x => new { x.user_id, x.feed_id });
                    table.ForeignKey(
                        name: "fk_muted_feeds_feeds_feed_id",
                        column: x => x.feed_id,
                        principalTable: "feeds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_muted_feeds_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "tag_changes",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    action = table.Column<string>(type: "text", nullable: false),
                    admin_user_id = table.Column<long>(type: "bigint", nullable: true),
                    at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    detail = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    tag_key = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tag_changes", x => x.id);
                    table.ForeignKey(
                        name: "fk_tag_changes_users_admin_user_id",
                        column: x => x.admin_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "tags",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    label = table.Column<string>(type: "text", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    starter_topics = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tags", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tag_feeds",
                columns: table => new
                {
                    tag_id = table.Column<long>(type: "bigint", nullable: false),
                    feed_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tag_feeds", x => new { x.tag_id, x.feed_id });
                    table.ForeignKey(
                        name: "fk_tag_feeds_feeds_feed_id",
                        column: x => x.feed_id,
                        principalTable: "feeds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tag_feeds_tags_tag_id",
                        column: x => x.tag_id,
                        principalTable: "tags",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "user_tags",
                columns: table => new
                {
                    user_id = table.Column<long>(type: "bigint", nullable: false),
                    tag_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_user_tags", x => new { x.user_id, x.tag_id });
                    table.ForeignKey(
                        name: "fk_user_tags_tags_tag_id",
                        column: x => x.tag_id,
                        principalTable: "tags",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_user_tags_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_muted_feeds_feed_id",
                table: "muted_feeds",
                column: "feed_id");

            migrationBuilder.CreateIndex(
                name: "ix_tag_changes_admin_user_id",
                table: "tag_changes",
                column: "admin_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_tag_feeds_feed_id",
                table: "tag_feeds",
                column: "feed_id");

            migrationBuilder.CreateIndex(
                name: "ix_tags_key",
                table: "tags",
                column: "key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_user_tags_tag_id",
                table: "user_tags",
                column: "tag_id");

            migrationBuilder.Sql("""
                CREATE OR REPLACE VIEW user_feeds AS
                SELECT s.user_id, s.feed_id FROM subscriptions s
                UNION
                SELECT ut.user_id, tf.feed_id
                FROM user_tags ut
                JOIN tag_feeds tf ON tf.tag_id = ut.tag_id
                WHERE NOT EXISTS (SELECT 1 FROM muted_feeds m WHERE m.user_id = ut.user_id AND m.feed_id = tf.feed_id);

                CREATE OR REPLACE VIEW active_feeds AS
                SELECT s.feed_id FROM subscriptions s
                UNION
                SELECT tf.feed_id FROM tag_feeds tf;
                """);

            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION move_subscriptions(from_feed_id bigint, to_feed_id bigint) RETURNS void
                LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, public, pg_temp
                AS $$
                    INSERT INTO public.subscriptions (user_id, feed_id, created_at)
                    SELECT s.user_id, to_feed_id, s.created_at FROM public.subscriptions s
                    WHERE s.feed_id = from_feed_id AND from_feed_id <> to_feed_id
                    ON CONFLICT (user_id, feed_id) DO NOTHING;
                    DELETE FROM public.subscriptions WHERE feed_id = from_feed_id AND from_feed_id <> to_feed_id;

                    INSERT INTO public.muted_feeds (user_id, feed_id, created_at)
                    SELECT m.user_id, to_feed_id, m.created_at FROM public.muted_feeds m
                    WHERE m.feed_id = from_feed_id AND from_feed_id <> to_feed_id
                    ON CONFLICT (user_id, feed_id) DO NOTHING;
                    DELETE FROM public.muted_feeds WHERE feed_id = from_feed_id AND from_feed_id <> to_feed_id;

                    WITH moved AS (
                        DELETE FROM public.tag_feeds WHERE feed_id = from_feed_id AND from_feed_id <> to_feed_id
                        RETURNING tag_id, created_at
                    ), added AS (
                        INSERT INTO public.tag_feeds (tag_id, feed_id, created_at)
                        SELECT tag_id, to_feed_id, created_at FROM moved
                        ON CONFLICT (tag_id, feed_id) DO NOTHING
                    )
                    INSERT INTO public.tag_changes (at, admin_user_id, action, tag_key, detail)
                    SELECT now(), NULL, 'feed_moved', t.key, left(source.url || ' → ' || target.url, 300)
                    FROM moved
                    JOIN public.tags t ON t.id = moved.tag_id
                    JOIN public.feeds source ON source.id = from_feed_id
                    JOIN public.feeds target ON target.id = to_feed_id
                    ORDER BY t.position, t.id;
                $$;
                """);
        }
    }
}
