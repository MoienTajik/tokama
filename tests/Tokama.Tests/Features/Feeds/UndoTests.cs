using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Features.Feeds.FeedsHarness;

namespace Tokama.Tests.Features.Feeds;

/// <summary>Remove and Undo. Undo takes a token the server issued, never a feed id.</summary>
public sealed class UndoTests(TestDb db) : IClassFixture<TestDb>
{
    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    private async Task<(long FeedId, string Title)> FollowAsync(TokamaWebFactory factory)
    {
        var now = factory.Clock.GetUtcNow();
        var title = $"Gear {Guid.NewGuid():N}";
        var feedId = await SeedFeedAsync(db, $"https://{Guid.NewGuid():N}.example/feed", now, title);
        await SeedSubscriptionAsync(db, feedId, now);
        return (feedId, title);
    }

    // The token of a "Removed" redirect: /feeds?removed=<token>
    private static string TokenOf(HttpResponseMessage removal) =>
        WebUtility.UrlDecode(removal.Headers.Location!.OriginalString["/feeds?removed=".Length..]);

    [Fact]
    public async Task Removing_a_feed_offers_Undo_and_Undo_follows_it_again()
    {
        await using var factory = Factory(db);
        var (feedId, title) = await FollowAsync(factory);
        using var client = factory.CreateSignedInClient();

        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feedId)));

        Assert.Equal(HttpStatusCode.Redirect, removal.StatusCode);
        Assert.StartsWith("/feeds?removed=", removal.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.Empty(await SubscribedFeedIdsAsync(db));
        Assert.Equal(1, await FeedCountAsync(db, await UrlOfAsync(feedId)));
        var page = await client.GetStringAsync(removal.Headers.Location, TestContext.Current.CancellationToken);
        Assert.Contains($"Removed <strong>{title}</strong>.", page, StringComparison.Ordinal);
        Assert.Matches("notice__actions\">\\s*<form[^>]*handler=undo", page);

        var undone = await PostFormAsync(client, "/feeds?handler=undo", ("token", TokenOf(removal)));

        Assert.Equal(HttpStatusCode.Redirect, undone.StatusCode);
        Assert.Equal($"/feeds?added={feedId}&next={feedId}", undone.Headers.Location?.OriginalString);
        Assert.Equal([feedId], await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task The_notice_stands_where_the_removed_row_was_and_above_it_after_Undo()
    {
        await using var factory = Factory(db);
        var now = factory.Clock.GetUtcNow();
        var feeds = new List<long>();
        foreach (var title in new[] { "Alpha", "Bravo", "Charlie" })
        {
            var feedId = await SeedFeedAsync(db, $"https://{Guid.NewGuid():N}.example/feed", now, title);
            await SeedSubscriptionAsync(db, feedId, now);
            feeds.Add(feedId);
        }

        using var client = factory.CreateSignedInClient();

        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feeds[1])), ("next", Id(feeds[2])));

        Assert.EndsWith($"&next={feeds[2]}", removal.Headers.Location!.OriginalString, StringComparison.Ordinal);
        var page = await client.GetStringAsync(removal.Headers.Location, TestContext.Current.CancellationToken);
        AssertNoticeAbove(page, "Charlie");

        var token = TokenOf(removal).Split("&next=")[0];
        var undone = await PostFormAsync(client, "/feeds?handler=undo", ("token", token));

        var restored = await client.GetStringAsync(undone.Headers.Location, TestContext.Current.CancellationToken);
        AssertNoticeAbove(restored, "Bravo");
        Assert.Contains("<strong>Bravo</strong> is back in your list.", restored, StringComparison.Ordinal);
        Assert.DoesNotContain("next digest", restored, StringComparison.Ordinal);
    }

    /// <summary>One notice, in the list, with no row between it and the row of <paramref name="title"/>.</summary>
    private static void AssertNoticeAbove(string page, string title)
    {
        Assert.DoesNotContain("class=\"feeds__notice\"", page, StringComparison.Ordinal);
        var after = Assert.Single(page.Split("<li class=\"row feeds__row-notice\" tabindex=\"-1\" autofocus>")[1..]);
        Assert.Contains($">{title}</span>", after.Split("<li class=\"row")[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Undo_needs_a_token_that_the_app_issued()
    {
        await using var factory = Factory(db);
        var (feedId, title) = await FollowAsync(factory);
        using var client = factory.CreateSignedInClient();
        await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feedId)));

        var bare = await PostFormAsync(client, "/feeds?handler=undo", ("feedId", Id(feedId)));
        var guess = await PostFormAsync(client, "/feeds?handler=undo", ("token", "nonsense"));

        Assert.Equal(HttpStatusCode.NotFound, bare.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, guess.StatusCode);
        Assert.Empty(await SubscribedFeedIdsAsync(db));
        // A feed that is not followed is not named back from the address.
        foreach (var url in new[] { $"/feeds?added={feedId}", $"/feeds?already={feedId}" })
        {
            Assert.DoesNotContain(title, await client.GetStringAsync(url, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task After_the_window_Undo_writes_nothing_and_says_so()
    {
        await using var factory = Factory(db);
        var (feedId, title) = await FollowAsync(factory);
        using var client = factory.CreateSignedInClient();
        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feedId)));
        var token = TokenOf(removal);
        factory.Clock.Advance(TimeSpan.FromMinutes(11));

        var late = await PostFormAsync(client, "/feeds?handler=undo", ("token", token));
        var notice = await client.GetStringAsync(removal.Headers.Location, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, late.StatusCode);
        Assert.Contains($"It’s too late to undo that. Add {title} again to follow it.", Text(await BodyAsync(late)), StringComparison.Ordinal);
        Assert.Empty(await SubscribedFeedIdsAsync(db));
        Assert.DoesNotContain("Removed", notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_add_box_still_adds_after_a_late_Undo()
    {
        await using var factory = Factory(db);
        var (feedId, _) = await FollowAsync(factory);
        var spare = await SeedFeedAsync(db, $"https://{Guid.NewGuid():N}.example/feed", factory.Clock.GetUtcNow());
        using var client = factory.CreateSignedInClient();
        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feedId)));
        factory.Clock.Advance(TimeSpan.FromMinutes(11));
        var late = await PostFormAsync(client, "/feeds?handler=undo", ("token", TokenOf(removal)));

        var added = await RenderedForm.SubmitAsync(client, late, "url", ("url", await UrlOfAsync(spare)));

        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        Assert.Equal([spare], await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task Undo_ten_minutes_after_the_removal_still_works()
    {
        await using var factory = Factory(db);
        var (feedId, _) = await FollowAsync(factory);
        using var client = factory.CreateSignedInClient();
        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feedId)));
        factory.Clock.Advance(TimeSpan.FromMinutes(9));

        var undone = await PostFormAsync(client, "/feeds?handler=undo", ("token", TokenOf(removal)));

        Assert.Equal(HttpStatusCode.Redirect, undone.StatusCode);
        Assert.Equal([feedId], await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task Undo_of_a_feed_that_no_longer_exists_is_a_404()
    {
        await using var factory = Factory(db);
        var (feedId, _) = await FollowAsync(factory);
        using var client = factory.CreateSignedInClient();
        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feedId)));
        await using (var context = db.NewContext())
        {
            await context.Feeds.Where(f => f.Id == feedId).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        }

        var undone = await PostFormAsync(client, "/feeds?handler=undo", ("token", TokenOf(removal)));

        Assert.Equal(HttpStatusCode.NotFound, undone.StatusCode);
        Assert.Empty(await SubscribedFeedIdsAsync(db));
    }

    [Fact]
    public async Task A_GET_never_writes()
    {
        await using var factory = Factory(db);
        var (feedId, _) = await FollowAsync(factory);
        using var client = factory.CreateSignedInClient();
        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feedId)));
        var token = Uri.EscapeDataString(TokenOf(removal));

        foreach (var url in new[] { $"/feeds?handler=undo&token={token}", $"/feeds?handler=remove&feedId={feedId}", $"/feeds?removed={token}" })
        {
            var response = await client.GetAsync(url, TestContext.Current.CancellationToken);

            Assert.True((int)response.StatusCode < 500, url);
            Assert.Empty(await SubscribedFeedIdsAsync(db));
        }
    }

    [Fact]
    public async Task Undo_cannot_pass_the_cap()
    {
        await using var factory = Factory(db);
        var (feedId, _) = await FollowAsync(factory);
        var now = factory.Clock.GetUtcNow();
        await SeedManyAsync(db, 199, now);
        using var client = factory.CreateSignedInClient();
        var removal = await PostFormAsync(client, "/feeds?handler=remove", ("feedId", Id(feedId)));
        var spare = await SeedFeedAsync(db, $"https://{Guid.NewGuid():N}.example/feed", now);
        await PostFormAsync(client, "/feeds", ("url", await UrlOfAsync(spare)));
        Assert.Equal(200, (await SubscribedFeedIdsAsync(db)).Count);

        var undone = await PostFormAsync(client, "/feeds?handler=undo", ("token", TokenOf(removal)));

        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        Assert.Contains("You follow 200 feeds, the most allowed.", Text(await BodyAsync(undone)), StringComparison.Ordinal);
        Assert.DoesNotContain(feedId, await SubscribedFeedIdsAsync(db));
    }

    private async Task<string> UrlOfAsync(long feedId)
    {
        await using var context = db.NewContext();
        return (await context.Feeds.FindAsync([feedId], TestContext.Current.CancellationToken))!.Url;
    }
}
