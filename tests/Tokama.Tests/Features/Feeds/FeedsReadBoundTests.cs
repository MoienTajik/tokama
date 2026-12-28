using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>
/// That <c>/feeds</c> reads <c>items</c> through an index, from the database's plan for the query. A class of its own,
/// so that the database's statistics come from this data alone.
/// </summary>
public sealed class FeedsReadBoundTests(TestDb db) : IClassFixture<TestDb>
{
    private const int _loudFeeds = 3;

    private const int _itemsOfLoud = 3000;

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
            // Rows mixed over the feeds in the order of time, as the fetcher inserts them.
            for (var n = _itemsOfLoud; n >= 1; n--)
            {
                var published = _now - TimeSpan.FromMinutes(10 * n);
                context.Items.AddRange((n <= 5 ? loud.Concat(small) : loud).Select(feed => new Item
                {
                    FeedId = feed,
                    Guid = n.ToString(CultureInfo.InvariantCulture),
                    Title = "A post",
                    Text = "Text",
                    PublishedAt = published,
                    FirstSeenAt = published.AddMinutes(1),
                    ContentHash = [1],
                }));
            }

            await context.SaveChangesAsync(Ct);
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
        await using var factory = new TokamaWebFactory(db.ConnectionString, testServices: services =>
            services.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(plan)));
        using var client = factory.CreateSignedInClient();

        await client.GetStringAsync("/feeds", Ct);

        TestContext.Current.TestOutputHelper!.WriteLine(string.Join('\n', plan.Lines));
        var ofItems = plan.Lines.Where(line => line.Contains("ix_items_", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(ofItems);
        // A line that reads the table (or its alias) names the index it goes through.
        Assert.DoesNotContain(plan.Lines, line => Regex.IsMatch(line, @"^(SCAN|SEARCH) (items|i\d*)\b(?!.* USING )"));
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

    /// <summary>Asks for the plan of each query on items, with its own parameters.</summary>
    private sealed class ExplainList : DbCommandInterceptor
    {
        public List<string> Lines { get; } = [];

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.Sql().Contains("FROM items", StringComparison.Ordinal))
            {
                await using var explain = command.Connection!.CreateCommand();
                explain.Transaction = command.Transaction;
#pragma warning disable CA2100 // The application's own query.
                explain.CommandText = "EXPLAIN QUERY PLAN " + command.CommandText;
#pragma warning restore CA2100
                foreach (SqliteParameter parameter in command.Parameters)
                {
                    var copy = explain.CreateParameter();
                    (copy.ParameterName, copy.Value) = (parameter.ParameterName, parameter.Value);
                    explain.Parameters.Add(copy);
                }

                await using var rows = await explain.ExecuteReaderAsync(cancellationToken);
                while (await rows.ReadAsync(cancellationToken))
                {
                    Lines.Add(rows.GetString(3));
                }
            }

            return result;
        }
    }
}
