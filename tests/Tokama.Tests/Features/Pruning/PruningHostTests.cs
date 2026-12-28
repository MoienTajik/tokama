using Microsoft.Extensions.Options;
using Tokama.Features.Fetching;
using Tokama.Features.Pruning;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Pruning;

public sealed class PruningHostTests(TestDb db) : IClassFixture<TestDb>
{
    [Theory]
    [InlineData("ItemDays", "29")]
    [InlineData("ItemDays", "0")]
    [InlineData("ItemDays", "-1")]
    [InlineData("OrphanFeedDays", "6")]
    public async Task A_limit_that_could_empty_a_table_stops_the_host(string option, string value)
    {
        using var host = TestHosts.BuildDigest(db.ConnectionString, new Dictionary<string, string?> { [$"Pruning:{option}"] = value });

        var refused = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));

        Assert.Contains(option, refused.Message, StringComparison.Ordinal);
    }

    // Slices cannot reference each other, so this test ties the two numbers.
    [Fact]
    public void A_feed_keeps_twice_what_a_fetch_can_store() => Assert.True(PruneRunner.KeepNewestPerFeed >= 2 * ItemMapper.MaxItemsPerFetch);
}
