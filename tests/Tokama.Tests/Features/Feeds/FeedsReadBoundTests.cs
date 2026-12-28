using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Tokama.Shared.Data;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>
/// How many rows of <c>items</c> <c>/feeds</c> reads, from the executed plan. A class of its own, so that the
/// database's statistics come from this data alone.
/// </summary>
public sealed class FeedsReadBoundTests(TestDb db) : IClassFixture<TestDb>
{
    private const int _loudFeeds = 3;

    private const int _itemsOfLoud = 3000;

    // 400 index entries to find where to start, then whole fetches from there on: at most 400 + 199 rows.
    private const int _mostPerFeed = 1000;

    private static readonly DateTimeOffset _now = DigestPageSeed.Now;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The hard case for the planner: the followed feeds are loud, but the average feed is small, so reading all of a
    // feed's rows and sorting them looks cheap.
    [Fact]
    public async Task Loud_feeds_among_many_small_ones_are_not_read_in_full()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        var loud = await FeedsAsync("loud", _loudFeeds);
        var small = await FeedsAsync("small", 300);
        await using (var context = db.NewContext())
        {
            // The hard case for the order too: an empty visibility map, as after a restore. Autovacuum must not fill it.
            await context.Database.ExecuteSqlRawAsync("ALTER TABLE items SET (autovacuum_enabled = false)", Ct);

            // Rows mixed over the feeds in the order of time, as the fetcher inserts them.
            await context.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO items (feed_id, guid, title, text, published_at, first_seen_at, content_hash)
                SELECT feed.id, n::text, 'A post', 'Text', moment.published, moment.published + interval '1 minute', '\x01'::bytea
                FROM generate_series({_itemsOfLoud}, 1, -1) n
                CROSS JOIN LATERAL (SELECT {_now} - n * interval '10 minutes' AS published) AS moment
                JOIN unnest({loud.Concat(small).ToArray()}) AS feed(id)
                    ON feed.id = ANY({loud}) OR n <= 5
                ORDER BY n DESC, feed.id
                """,
                Ct);
        }

        await reader.SubscribeAsync(small[0]);

        // Statistics from when the reader followed one feed: the database expects about one subscription.
        await using (var context = db.NewContext())
        {
            await context.Database.ExecuteSqlRawAsync("ANALYZE items", Ct);
            await context.Database.ExecuteSqlRawAsync("ANALYZE subscriptions", Ct);
        }

        await using (var context = db.NewContext())
        {
            await context.Subscriptions.ExecuteDeleteAsync(Ct);
        }

        foreach (var feed in loud)
        {
            await reader.SubscribeAsync(feed);
        }

        var plan = new ExplainList();
        // One connection that is not reset between uses, so what the request leaves set on it can be asked for.
        var oneConnection = new NpgsqlConnectionStringBuilder(db.ConnectionString) { MaxPoolSize = 1, NoResetOnClose = true };
        await using var factory = new TokamaWebFactory(oneConnection.ConnectionString, testServices: services =>
            services.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(plan)));
        using var client = factory.CreateSignedInClient();

        await client.GetStringAsync("/feeds", Ct);

        var report = $"Rows of items read: {plan.ItemRowsRead}, for {_loudFeeds} followed feeds of {_itemsOfLoud}.\n{plan.Text}";
        TestContext.Current.TestOutputHelper!.WriteLine(report);
        Assert.True(plan.ItemRowsRead > 0 && plan.ItemRowsRead <= _mostPerFeed * _loudFeeds, report);
    }

    private async Task<long[]> FeedsAsync(string name, int count)
    {
        var ids = new long[count];
        for (var i = 0; i < count; i++)
        {
            ids[i] = await SeedFeedAsync(
                db, $"https://{Guid.NewGuid():N}.example/feed", _now.AddDays(-60), title: $"{name} {i}", lastFetchedAt: _now);
        }

        return ids;
    }

    /// <summary>Runs the list's query once more under EXPLAIN ANALYZE, with its own parameters.</summary>
    private sealed class ExplainList : DbCommandInterceptor
    {
        public long ItemRowsRead { get; private set; }

        public string Text { get; private set; } = "";

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM items", StringComparison.Ordinal))
            {
                await using var explain = (NpgsqlCommand)command.Connection!.CreateCommand();
#pragma warning disable CA2100 // The application's own query.
                explain.CommandText = "EXPLAIN (ANALYZE, FORMAT JSON) " + command.CommandText;
#pragma warning restore CA2100
                foreach (NpgsqlParameter parameter in command.Parameters)
                {
                    explain.Parameters.Add(parameter.Clone());
                }

                using var json = JsonDocument.Parse((string)(await explain.ExecuteScalarAsync(cancellationToken))!);
                var lines = new List<string>();
                ItemRowsRead += Read(json.RootElement[0].GetProperty("Plan"), 0, lines);
                Text += string.Join('\n', lines) + '\n';
            }

            return result;
        }

        // Every scan of items, whatever its alias: the rows it gave back or threw away, over all its loops.
        private static long Read(JsonElement node, int depth, List<string> lines)
        {
            string Text(string name) => node.TryGetProperty(name, out var value) ? value.GetString()! : "";
            double Number(string name) => node.TryGetProperty(name, out var value) ? value.GetDouble() : 0;
            var removed = Number("Rows Removed by Filter") + Number("Rows Removed by Index Recheck");
            lines.Add(FormattableString.Invariant(
                $"{new string(' ', 2 * depth)}{Text("Node Type")} {Text("Relation Name")} {Text("Alias")} {Text("Index Name")} (rows={Number("Actual Rows")} loops={Number("Actual Loops")} removed={removed})"));
            var own = Text("Relation Name") == "items" ? (long)((Number("Actual Rows") + removed) * Number("Actual Loops")) : 0;
            return own + (node.TryGetProperty("Plans", out var plans) ? plans.EnumerateArray().Sum(p => Read(p, depth + 1, lines)) : 0);
        }
    }
}
