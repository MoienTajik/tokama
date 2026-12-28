using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tokama.Shared.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "account",
                columns: table => new
                {
                    id = table.Column<short>(type: "INTEGER", nullable: false),
                    password_hash = table.Column<string>(type: "TEXT", nullable: true),
                    session_stamp = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_account", x => x.id);
                    table.CheckConstraint("ck_account_one_row", "id = 1");
                    table.CheckConstraint("ck_account_stamp_with_password", "(password_hash IS NULL) = (session_stamp IS NULL)");
                });

            migrationBuilder.CreateTable(
                name: "allowed_home_hosts",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    host = table.Column<string>(type: "TEXT", nullable: false),
                    port = table.Column<int>(type: "INTEGER", nullable: false),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_allowed_home_hosts", x => x.id);
                    table.CheckConstraint("ck_allowed_home_hosts_port", "port BETWEEN 1 AND 65535");
                });

            migrationBuilder.CreateTable(
                name: "api_keys",
                columns: table => new
                {
                    id = table.Column<short>(type: "INTEGER", nullable: false),
                    provider = table.Column<string>(type: "TEXT", nullable: false),
                    model = table.Column<string>(type: "TEXT", nullable: false),
                    ciphertext = table.Column<byte[]>(type: "BLOB", nullable: false),
                    last4 = table.Column<string>(type: "TEXT", nullable: false),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    invalid_reason = table.Column<string>(type: "TEXT", nullable: true),
                    checked_at = table.Column<long>(type: "INTEGER", nullable: false),
                    updated_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_api_keys", x => x.id);
                    table.CheckConstraint("ck_api_keys_one_row", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "book_exclusions",
                columns: table => new
                {
                    kind = table.Column<string>(type: "TEXT", nullable: false),
                    source_id = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_book_exclusions", x => new { x.kind, x.source_id });
                });

            migrationBuilder.CreateTable(
                name: "book_settings",
                columns: table => new
                {
                    id = table.Column<short>(type: "INTEGER", nullable: false),
                    enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    day_of_week = table.Column<short>(type: "INTEGER", nullable: false),
                    local_time = table.Column<TimeOnly>(type: "TEXT", nullable: false),
                    minimum = table.Column<short>(type: "INTEGER", nullable: false),
                    offered_at = table.Column<long>(type: "INTEGER", nullable: true),
                    next_at = table.Column<long>(type: "INTEGER", nullable: true),
                    retrying = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    last_book_day = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    locked_until = table.Column<long>(type: "INTEGER", nullable: true),
                    last_skipped_at = table.Column<long>(type: "INTEGER", nullable: true),
                    last_skipped_reason = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "own"),
                    asked_at = table.Column<string>(type: "TEXT", nullable: false, defaultValueSql: "'[]'"),
                    run_starts = table.Column<string>(type: "TEXT", nullable: false, defaultValueSql: "'[]'"),
                    kindle_address = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_book_settings", x => x.id);
                    table.CheckConstraint("ck_book_settings_one_row", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "books",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    due_at = table.Column<long>(type: "INTEGER", nullable: false),
                    book_date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    title = table.Column<string>(type: "TEXT", nullable: true),
                    opening = table.Column<string>(type: "TEXT", nullable: true),
                    cover = table.Column<string>(type: "TEXT", nullable: true),
                    content = table.Column<string>(type: "TEXT", nullable: true),
                    words = table.Column<int>(type: "INTEGER", nullable: false),
                    problem = table.Column<string>(type: "TEXT", nullable: true),
                    attempts = table.Column<short>(type: "INTEGER", nullable: false),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false),
                    ready_at = table.Column<long>(type: "INTEGER", nullable: true),
                    provider = table.Column<string>(type: "TEXT", nullable: true),
                    model = table.Column<string>(type: "TEXT", nullable: true),
                    input_tokens = table.Column<int>(type: "INTEGER", nullable: false),
                    output_tokens = table.Column<int>(type: "INTEGER", nullable: false),
                    cache_read_tokens = table.Column<int>(type: "INTEGER", nullable: false),
                    cache_write_tokens = table.Column<int>(type: "INTEGER", nullable: false),
                    cost_usd = table.Column<decimal>(type: "TEXT", precision: 12, scale: 6, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_books", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "chosen_tags",
                columns: table => new
                {
                    key = table.Column<string>(type: "TEXT", nullable: false),
                    feeds = table.Column<string>(type: "TEXT", nullable: false),
                    seen = table.Column<string>(type: "TEXT", nullable: false),
                    chosen_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_chosen_tags", x => x.key);
                });

            migrationBuilder.CreateTable(
                name: "digests",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    trigger = table.Column<string>(type: "TEXT", nullable: false),
                    error_kind = table.Column<string>(type: "TEXT", nullable: true),
                    window_start = table.Column<long>(type: "INTEGER", nullable: false),
                    window_end = table.Column<long>(type: "INTEGER", nullable: false),
                    started_at = table.Column<long>(type: "INTEGER", nullable: false),
                    finished_at = table.Column<long>(type: "INTEGER", nullable: true),
                    provider = table.Column<string>(type: "TEXT", nullable: true),
                    model = table.Column<string>(type: "TEXT", nullable: true),
                    headline = table.Column<string>(type: "TEXT", nullable: true),
                    input_tokens = table.Column<int>(type: "INTEGER", nullable: false),
                    output_tokens = table.Column<int>(type: "INTEGER", nullable: false),
                    cache_read_tokens = table.Column<int>(type: "INTEGER", nullable: false),
                    cache_write_tokens = table.Column<int>(type: "INTEGER", nullable: false),
                    cost_usd = table.Column<decimal>(type: "TEXT", precision: 12, scale: 6, nullable: false),
                    items_in_window = table.Column<int>(type: "INTEGER", nullable: false),
                    items_considered = table.Column<int>(type: "INTEGER", nullable: false),
                    items_dropped = table.Column<int>(type: "INTEGER", nullable: false),
                    excerpt_chars = table.Column<int>(type: "INTEGER", nullable: false),
                    tabs = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_digests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "extension_tokens",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    token_hash = table.Column<byte[]>(type: "BLOB", nullable: false),
                    session_stamp = table.Column<string>(type: "TEXT", nullable: false),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false),
                    connected_at = table.Column<long>(type: "INTEGER", nullable: true),
                    last_used_at = table.Column<long>(type: "INTEGER", nullable: true),
                    browser = table.Column<string>(type: "TEXT", nullable: true),
                    system = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_extension_tokens", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "interest_answers",
                columns: table => new
                {
                    topic = table.Column<string>(type: "TEXT", nullable: false),
                    answered_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_interest_answers", x => x.topic);
                });

            migrationBuilder.CreateTable(
                name: "interests",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    text = table.Column<string>(type: "TEXT", nullable: false),
                    saved_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_interests", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "mail_account",
                columns: table => new
                {
                    id = table.Column<short>(type: "INTEGER", nullable: false),
                    kind = table.Column<string>(type: "TEXT", nullable: false),
                    host = table.Column<string>(type: "TEXT", nullable: false),
                    port = table.Column<int>(type: "INTEGER", nullable: false),
                    security = table.Column<string>(type: "TEXT", nullable: false),
                    user_name = table.Column<string>(type: "TEXT", nullable: true),
                    password = table.Column<byte[]>(type: "BLOB", nullable: true),
                    from_address = table.Column<string>(type: "TEXT", nullable: false),
                    to_address = table.Column<string>(type: "TEXT", nullable: false),
                    site_address = table.Column<string>(type: "TEXT", nullable: false),
                    message_tag = table.Column<string>(type: "TEXT", nullable: false),
                    connected_at = table.Column<long>(type: "INTEGER", nullable: false),
                    updated_at = table.Column<long>(type: "INTEGER", nullable: false),
                    last_sent_at = table.Column<long>(type: "INTEGER", nullable: true),
                    last_failed_at = table.Column<long>(type: "INTEGER", nullable: true),
                    last_error = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_mail_account", x => x.id);
                    table.CheckConstraint("ck_mail_account_one_row", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "notification_settings",
                columns: table => new
                {
                    id = table.Column<short>(type: "INTEGER", nullable: false),
                    digest_ready = table.Column<bool>(type: "INTEGER", nullable: false),
                    updated_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notification_settings", x => x.id);
                    table.CheckConstraint("ck_notification_settings_one_row", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "save_note_calls",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    called_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_save_note_calls", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "saves",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    url = table.Column<string>(type: "TEXT", nullable: false),
                    canonical_url = table.Column<string>(type: "TEXT", nullable: false),
                    title = table.Column<string>(type: "TEXT", nullable: false),
                    kind = table.Column<string>(type: "TEXT", nullable: false),
                    read_minutes = table.Column<short>(type: "INTEGER", nullable: false),
                    truncated = table.Column<bool>(type: "INTEGER", nullable: false),
                    saved_at = table.Column<long>(type: "INTEGER", nullable: false),
                    archived_at = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_saves", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "schedules",
                columns: table => new
                {
                    id = table.Column<short>(type: "INTEGER", nullable: false),
                    time_zone = table.Column<string>(type: "TEXT", nullable: false),
                    days = table.Column<string>(type: "TEXT", nullable: false),
                    times = table.Column<string>(type: "TEXT", nullable: false),
                    next_due_at = table.Column<long>(type: "INTEGER", nullable: false),
                    locked_until = table.Column<long>(type: "INTEGER", nullable: true),
                    run_now_at = table.Column<long>(type: "INTEGER", nullable: true),
                    updated_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_schedules", x => x.id);
                    table.CheckConstraint("ck_schedules_one_row", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "updates",
                columns: table => new
                {
                    id = table.Column<short>(type: "INTEGER", nullable: false),
                    running_version = table.Column<string>(type: "TEXT", nullable: true),
                    previous_version = table.Column<string>(type: "TEXT", nullable: true),
                    check_enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    asked_at = table.Column<long>(type: "INTEGER", nullable: true),
                    answered_at = table.Column<long>(type: "INTEGER", nullable: true),
                    failed_at = table.Column<long>(type: "INTEGER", nullable: true),
                    latest_version = table.Column<string>(type: "TEXT", nullable: true),
                    latest_published_at = table.Column<long>(type: "INTEGER", nullable: true),
                    latest_notes = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_updates", x => x.id);
                    table.CheckConstraint("ck_updates_one_row", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "feeds",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    url = table.Column<string>(type: "TEXT", nullable: false),
                    site_url = table.Column<string>(type: "TEXT", nullable: true),
                    title = table.Column<string>(type: "TEXT", nullable: true),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    etag = table.Column<string>(type: "TEXT", nullable: true),
                    last_modified = table.Column<string>(type: "TEXT", nullable: true),
                    next_fetch_at = table.Column<long>(type: "INTEGER", nullable: false),
                    fetch_interval = table.Column<long>(type: "INTEGER", nullable: false),
                    consecutive_errors = table.Column<int>(type: "INTEGER", nullable: false),
                    last_error_kind = table.Column<string>(type: "TEXT", nullable: true),
                    last_fetched_at = table.Column<long>(type: "INTEGER", nullable: true),
                    locked_until = table.Column<long>(type: "INTEGER", nullable: true),
                    orphaned_at = table.Column<long>(type: "INTEGER", nullable: true),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false),
                    allowed_home_host_id = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_feeds", x => x.id);
                    table.ForeignKey(
                        name: "fk_feeds_allowed_home_hosts_allowed_home_host_id",
                        column: x => x.allowed_home_host_id,
                        principalTable: "allowed_home_hosts",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "book_sends",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    book_id = table.Column<long>(type: "INTEGER", nullable: true),
                    kind = table.Column<string>(type: "TEXT", nullable: false),
                    to_address = table.Column<string>(type: "TEXT", nullable: true),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    attempts = table.Column<int>(type: "INTEGER", nullable: false),
                    next_attempt_at = table.Column<long>(type: "INTEGER", nullable: false),
                    locked_until = table.Column<long>(type: "INTEGER", nullable: true),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false),
                    sent_at = table.Column<long>(type: "INTEGER", nullable: true),
                    last_error = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_book_sends", x => x.id);
                    table.ForeignKey(
                        name: "fk_book_sends_books_book_id",
                        column: x => x.book_id,
                        principalTable: "books",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "book_sources",
                columns: table => new
                {
                    book_id = table.Column<long>(type: "INTEGER", nullable: false),
                    number = table.Column<short>(type: "INTEGER", nullable: false),
                    kind = table.Column<string>(type: "TEXT", nullable: false),
                    source_id = table.Column<long>(type: "INTEGER", nullable: false),
                    title = table.Column<string>(type: "TEXT", nullable: false),
                    url = table.Column<string>(type: "TEXT", nullable: true),
                    site = table.Column<string>(type: "TEXT", nullable: false),
                    filled = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_book_sources", x => new { x.book_id, x.number });
                    table.ForeignKey(
                        name: "fk_book_sources_books_book_id",
                        column: x => x.book_id,
                        principalTable: "books",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "digest_rejections",
                columns: table => new
                {
                    digest_id = table.Column<long>(type: "INTEGER", nullable: false),
                    round = table.Column<short>(type: "INTEGER", nullable: false),
                    kind = table.Column<string>(type: "TEXT", nullable: false),
                    count = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_digest_rejections", x => new { x.digest_id, x.round, x.kind });
                    table.ForeignKey(
                        name: "fk_digest_rejections_digests_digest_id",
                        column: x => x.digest_id,
                        principalTable: "digests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    kind = table.Column<string>(type: "TEXT", nullable: false),
                    digest_id = table.Column<long>(type: "INTEGER", nullable: true),
                    book_id = table.Column<long>(type: "INTEGER", nullable: true),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    attempts = table.Column<int>(type: "INTEGER", nullable: false),
                    next_attempt_at = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false),
                    locked_until = table.Column<long>(type: "INTEGER", nullable: true),
                    sent_at = table.Column<long>(type: "INTEGER", nullable: true),
                    last_error = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notifications", x => x.id);
                    table.CheckConstraint("ck_notifications_digest_or_book", "(digest_id IS NULL) <> (book_id IS NULL)");
                    table.ForeignKey(
                        name: "fk_notifications_books_book_id",
                        column: x => x.book_id,
                        principalTable: "books",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_notifications_digests_digest_id",
                        column: x => x.digest_id,
                        principalTable: "digests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "save_digest_notes",
                columns: table => new
                {
                    save_id = table.Column<long>(type: "INTEGER", nullable: false),
                    status = table.Column<string>(type: "TEXT", nullable: false),
                    error_kind = table.Column<string>(type: "TEXT", nullable: true),
                    summary = table.Column<string>(type: "TEXT", nullable: true),
                    points = table.Column<string>(type: "TEXT", nullable: true),
                    verdict = table.Column<string>(type: "TEXT", nullable: true),
                    verdict_why = table.Column<string>(type: "TEXT", nullable: true),
                    provider = table.Column<string>(type: "TEXT", nullable: true),
                    model = table.Column<string>(type: "TEXT", nullable: true),
                    input_tokens = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    output_tokens = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    cache_read_tokens = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    cache_write_tokens = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    cost_usd = table.Column<decimal>(type: "TEXT", precision: 12, scale: 6, nullable: false, defaultValue: 0m),
                    written_at = table.Column<long>(type: "INTEGER", nullable: true),
                    due_at = table.Column<long>(type: "INTEGER", nullable: true),
                    locked_until = table.Column<long>(type: "INTEGER", nullable: true),
                    attempts = table.Column<short>(type: "INTEGER", nullable: false, defaultValue: (short)0),
                    retries = table.Column<short>(type: "INTEGER", nullable: false, defaultValue: (short)0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_save_digest_notes", x => x.save_id);
                    table.ForeignKey(
                        name: "fk_save_digest_notes_saves_save_id",
                        column: x => x.save_id,
                        principalTable: "saves",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "save_texts",
                columns: table => new
                {
                    save_id = table.Column<long>(type: "INTEGER", nullable: false),
                    text = table.Column<string>(type: "TEXT", nullable: false),
                    segments = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_save_texts", x => x.save_id);
                    table.ForeignKey(
                        name: "fk_save_texts_saves_save_id",
                        column: x => x.save_id,
                        principalTable: "saves",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "feed_icons",
                columns: table => new
                {
                    feed_id = table.Column<long>(type: "INTEGER", nullable: false),
                    content = table.Column<byte[]>(type: "BLOB", nullable: true),
                    format = table.Column<string>(type: "TEXT", nullable: true),
                    version = table.Column<string>(type: "TEXT", nullable: true),
                    next_check_at = table.Column<long>(type: "INTEGER", nullable: false),
                    locked_until = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_feed_icons", x => x.feed_id);
                    table.ForeignKey(
                        name: "fk_feed_icons_feeds_feed_id",
                        column: x => x.feed_id,
                        principalTable: "feeds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "items",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    feed_id = table.Column<long>(type: "INTEGER", nullable: false),
                    guid = table.Column<string>(type: "TEXT", nullable: false),
                    url = table.Column<string>(type: "TEXT", nullable: true),
                    canonical_url = table.Column<string>(type: "TEXT", nullable: true),
                    author = table.Column<string>(type: "TEXT", nullable: true),
                    title = table.Column<string>(type: "TEXT", nullable: false),
                    text = table.Column<string>(type: "TEXT", nullable: false),
                    published_at = table.Column<long>(type: "INTEGER", nullable: false),
                    first_seen_at = table.Column<long>(type: "INTEGER", nullable: false),
                    content_hash = table.Column<byte[]>(type: "BLOB", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_items", x => x.id);
                    table.ForeignKey(
                        name: "fk_items_feeds_feed_id",
                        column: x => x.feed_id,
                        principalTable: "feeds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "subscriptions",
                columns: table => new
                {
                    feed_id = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_subscriptions", x => x.feed_id);
                    table.ForeignKey(
                        name: "fk_subscriptions_feeds_feed_id",
                        column: x => x.feed_id,
                        principalTable: "feeds",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "digest_items",
                columns: table => new
                {
                    digest_id = table.Column<long>(type: "INTEGER", nullable: false),
                    item_id = table.Column<long>(type: "INTEGER", nullable: false),
                    score = table.Column<short>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_digest_items", x => new { x.digest_id, x.item_id });
                    table.ForeignKey(
                        name: "fk_digest_items_digests_digest_id",
                        column: x => x.digest_id,
                        principalTable: "digests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_digest_items_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "item_pages",
                columns: table => new
                {
                    item_id = table.Column<long>(type: "INTEGER", nullable: false),
                    feed_id = table.Column<long>(type: "INTEGER", nullable: false),
                    due_at = table.Column<long>(type: "INTEGER", nullable: false),
                    locked_until = table.Column<long>(type: "INTEGER", nullable: true),
                    state = table.Column<string>(type: "TEXT", nullable: true),
                    text = table.Column<string>(type: "TEXT", nullable: true),
                    checked_at = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_item_pages", x => x.item_id);
                    table.ForeignKey(
                        name: "fk_item_pages_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "picks",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    digest_id = table.Column<long>(type: "INTEGER", nullable: false),
                    item_id = table.Column<long>(type: "INTEGER", nullable: true),
                    rank = table.Column<short>(type: "INTEGER", nullable: false),
                    tab = table.Column<string>(type: "TEXT", nullable: false),
                    rule = table.Column<string>(type: "TEXT", nullable: false),
                    weight = table.Column<string>(type: "TEXT", nullable: false),
                    is_urgent = table.Column<bool>(type: "INTEGER", nullable: false),
                    is_update = table.Column<bool>(type: "INTEGER", nullable: false),
                    exceptional_reason = table.Column<string>(type: "TEXT", nullable: true),
                    summary = table.Column<string>(type: "TEXT", nullable: false),
                    why = table.Column<string>(type: "TEXT", nullable: false),
                    evidence = table.Column<string>(type: "TEXT", nullable: false),
                    title = table.Column<string>(type: "TEXT", nullable: false),
                    source_title = table.Column<string>(type: "TEXT", nullable: false),
                    url = table.Column<string>(type: "TEXT", nullable: true),
                    author = table.Column<string>(type: "TEXT", nullable: true),
                    published_at = table.Column<long>(type: "INTEGER", nullable: false),
                    also_covered = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_picks", x => x.id);
                    table.ForeignKey(
                        name: "fk_picks_digests_digest_id",
                        column: x => x.digest_id,
                        principalTable: "digests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_picks_items_item_id",
                        column: x => x.item_id,
                        principalTable: "items",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "missed_picks",
                columns: table => new
                {
                    digest_id = table.Column<long>(type: "INTEGER", nullable: false),
                    item_id = table.Column<long>(type: "INTEGER", nullable: false),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_missed_picks", x => new { x.digest_id, x.item_id });
                    table.ForeignKey(
                        name: "fk_missed_picks_digest_items_digest_id_item_id",
                        columns: x => new { x.digest_id, x.item_id },
                        principalTable: "digest_items",
                        principalColumns: new[] { "digest_id", "item_id" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "feedback_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    digest_id = table.Column<long>(type: "INTEGER", nullable: false),
                    pick_id = table.Column<long>(type: "INTEGER", nullable: true),
                    item_id = table.Column<long>(type: "INTEGER", nullable: true),
                    action = table.Column<string>(type: "TEXT", nullable: false),
                    reason = table.Column<string>(type: "TEXT", nullable: true),
                    created_at = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_feedback_events", x => x.id);
                    table.ForeignKey(
                        name: "fk_feedback_events_digests_digest_id",
                        column: x => x.digest_id,
                        principalTable: "digests",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_feedback_events_picks_pick_id",
                        column: x => x.pick_id,
                        principalTable: "picks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pick_states",
                columns: table => new
                {
                    pick_id = table.Column<long>(type: "INTEGER", nullable: false),
                    rating = table.Column<string>(type: "TEXT", nullable: true),
                    reason = table.Column<string>(type: "TEXT", nullable: true),
                    rated_at = table.Column<long>(type: "INTEGER", nullable: true),
                    read_at = table.Column<long>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pick_states", x => x.pick_id);
                    table.ForeignKey(
                        name: "fk_pick_states_picks_pick_id",
                        column: x => x.pick_id,
                        principalTable: "picks",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "account",
                columns: new[] { "id", "password_hash", "session_stamp" },
                values: new object[] { (short)1, null, null });

            migrationBuilder.InsertData(
                table: "updates",
                columns: new[] { "id", "answered_at", "asked_at", "check_enabled", "failed_at", "latest_notes", "latest_published_at", "latest_version", "previous_version", "running_version" },
                values: new object[] { (short)1, null, null, true, null, null, null, null, null, null });

            migrationBuilder.CreateIndex(
                name: "ix_allowed_home_hosts_host_port",
                table: "allowed_home_hosts",
                columns: new[] { "host", "port" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_automatic",
                table: "book_sends",
                column: "book_id",
                unique: true,
                filter: "kind = 'book'");

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_book_id",
                table: "book_sends",
                column: "book_id");

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_created_at",
                table: "book_sends",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_book_sends_next_attempt_at",
                table: "book_sends",
                column: "next_attempt_at",
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_book_settings_next_at",
                table: "book_settings",
                column: "next_at",
                filter: "next_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_books_book_date",
                table: "books",
                column: "book_date",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_digest_items_item_id",
                table: "digest_items",
                column: "item_id");

            migrationBuilder.CreateIndex(
                name: "ix_digests_started_at",
                table: "digests",
                column: "started_at");

            migrationBuilder.CreateIndex(
                name: "ix_extension_tokens_token_hash",
                table: "extension_tokens",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_feedback_events_created_at",
                table: "feedback_events",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "ix_feedback_events_digest_id",
                table: "feedback_events",
                column: "digest_id");

            migrationBuilder.CreateIndex(
                name: "ix_feedback_events_pick_id",
                table: "feedback_events",
                column: "pick_id");

            migrationBuilder.CreateIndex(
                name: "ix_feeds_allowed_home_host_id",
                table: "feeds",
                column: "allowed_home_host_id");

            migrationBuilder.CreateIndex(
                name: "ix_feeds_next_fetch_at",
                table: "feeds",
                column: "next_fetch_at",
                filter: "status <> 'gone'");

            migrationBuilder.CreateIndex(
                name: "ix_feeds_url",
                table: "feeds",
                column: "url",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_interests_saved_at",
                table: "interests",
                column: "saved_at");

            migrationBuilder.CreateIndex(
                name: "ix_item_pages_due_at_item_id",
                table: "item_pages",
                columns: new[] { "due_at", "item_id" },
                filter: "checked_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_item_pages_feed_id_checked_at",
                table: "item_pages",
                columns: new[] { "feed_id", "checked_at" });

            migrationBuilder.CreateIndex(
                name: "ix_items_feed_id_first_seen_at",
                table: "items",
                columns: new[] { "feed_id", "first_seen_at" });

            migrationBuilder.CreateIndex(
                name: "ix_items_feed_id_guid",
                table: "items",
                columns: new[] { "feed_id", "guid" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_items_first_seen_at",
                table: "items",
                column: "first_seen_at");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_book_id",
                table: "notifications",
                column: "book_id");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_digest_id",
                table: "notifications",
                column: "digest_id");

            migrationBuilder.CreateIndex(
                name: "ix_notifications_kind_book_id",
                table: "notifications",
                columns: new[] { "kind", "book_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_kind_digest_id",
                table: "notifications",
                columns: new[] { "kind", "digest_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_notifications_next_attempt_at",
                table: "notifications",
                column: "next_attempt_at",
                filter: "status = 'pending'");

            migrationBuilder.CreateIndex(
                name: "ix_picks_digest_id_rank",
                table: "picks",
                columns: new[] { "digest_id", "rank" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_picks_item_id",
                table: "picks",
                column: "item_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_save_digest_notes_due_at",
                table: "save_digest_notes",
                column: "due_at",
                filter: "due_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_saves_canonical_url",
                table: "saves",
                column: "canonical_url",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_saves_saved_at",
                table: "saves",
                column: "saved_at",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_schedules_next_due_at",
                table: "schedules",
                column: "next_due_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "account");

            migrationBuilder.DropTable(
                name: "api_keys");

            migrationBuilder.DropTable(
                name: "book_exclusions");

            migrationBuilder.DropTable(
                name: "book_sends");

            migrationBuilder.DropTable(
                name: "book_settings");

            migrationBuilder.DropTable(
                name: "book_sources");

            migrationBuilder.DropTable(
                name: "chosen_tags");

            migrationBuilder.DropTable(
                name: "digest_rejections");

            migrationBuilder.DropTable(
                name: "extension_tokens");

            migrationBuilder.DropTable(
                name: "feed_icons");

            migrationBuilder.DropTable(
                name: "feedback_events");

            migrationBuilder.DropTable(
                name: "interest_answers");

            migrationBuilder.DropTable(
                name: "interests");

            migrationBuilder.DropTable(
                name: "item_pages");

            migrationBuilder.DropTable(
                name: "mail_account");

            migrationBuilder.DropTable(
                name: "missed_picks");

            migrationBuilder.DropTable(
                name: "notification_settings");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "pick_states");

            migrationBuilder.DropTable(
                name: "save_digest_notes");

            migrationBuilder.DropTable(
                name: "save_note_calls");

            migrationBuilder.DropTable(
                name: "save_texts");

            migrationBuilder.DropTable(
                name: "schedules");

            migrationBuilder.DropTable(
                name: "subscriptions");

            migrationBuilder.DropTable(
                name: "updates");

            migrationBuilder.DropTable(
                name: "digest_items");

            migrationBuilder.DropTable(
                name: "books");

            migrationBuilder.DropTable(
                name: "picks");

            migrationBuilder.DropTable(
                name: "saves");

            migrationBuilder.DropTable(
                name: "digests");

            migrationBuilder.DropTable(
                name: "items");

            migrationBuilder.DropTable(
                name: "feeds");

            migrationBuilder.DropTable(
                name: "allowed_home_hosts");
        }
    }
}
