using System.Net;
using AngleSharp.Html.Parser;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Tokama.Features.Interests;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Interests;

/// <summary>"Lower this topic?" under the picks of <c>/today</c>, through the page and its form.</summary>
public sealed class TuneTopicTests(TestDb db, BrowserFixture browser) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    private const string _energy = "Home energy";
    private const string _card = "form[action='/interests?handler=Tune']";
    private const string _notice = ".interests__result";

    private static readonly DateTimeOffset _now = DigestPageSeed.Now;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static InterestsTopicRow Row(string name, string weight = "high") => new(name, weight, "what is new");

    private static string List(params InterestsTopicRow[] rows) =>
        InterestsLayout.Write(new("I fix old houses.", "", [new InterestsTab("Home", rows)], "", "", ""));

    /// <summary>A reader with today's digest, a saved list and nothing rated.</summary>
    private sealed class Reader(TestDb db, DigestPageSeed seed, long digestId)
    {
        private int _rank;

        public DigestPageSeed Seed => seed;

        /// <summary><paramref name="count"/> picks under <paramref name="rule"/>, each with this rating.</summary>
        public async Task<List<long>> RateAsync(
            string rule, int count = 3, PickRating rating = PickRating.NotInterested, RatingReason? reason = RatingReason.OffTopic,
            PickWeight weight = PickWeight.High, DateTimeOffset? at = null)
        {
            var ids = new List<long>();
            for (var i = 0; i < count; i++)
            {
                var id = await seed.PickAsync(digestId, ++_rank, $"Pick {_rank}", p => (p.Rule, p.Weight) = (rule, weight));
                await seed.StateAsync(
                    id, rating, rating == PickRating.NotInterested ? reason : null, ratedAt: at ?? _now.AddHours(-1));
                ids.Add(id);
            }

            return ids;
        }

        public Task SaveListAsync(string text, DateTimeOffset at) =>
            seed.SqlAsync($"INSERT INTO interests (text, saved_at) VALUES ({text}, {at})");

        public async Task<List<string>> VersionsAsync()
        {
            await using var context = db.NewContext();
            return await context.Interests
                .OrderBy(i => i.SavedAt).ThenBy(i => i.Id).Select(i => i.Text).ToListAsync(Ct);
        }

        public async Task<List<string>> AnswersAsync()
        {
            await using var context = db.NewContext();
            return await context.InterestAnswers.Select(a => a.Topic).ToListAsync(Ct);
        }
    }

    private async Task<Reader> ReaderAsync(string list)
    {
        var seed = await DigestPageSeed.CreateAsync(db);
        var reader = new Reader(db, seed, await seed.DigestAsync());
        await reader.SaveListAsync(list, _now.AddDays(-2));
        await seed.FeedAsync();
        await seed.KeyAsync();
        return reader;
    }

    private static Task<TodayPage> TodayAsync(HttpClient client) => TodayPage.GetAsync(client);

    /// <summary>Posts a button of the card as the page <paramref name="page"/> would, and follows to <c>/today</c>.</summary>
    private static async Task<TodayPage> PressAsync(HttpClient client, TodayPage page, string topic, string act)
    {
        var response = await SignInTestClient.PostFormAsync(
            client, "/interests?handler=Tune", page.Html, ("topic", topic), ("act", act));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("/today", response.RequestMessage!.RequestUri!.PathAndQuery);
        var html = await response.Content.ReadAsStringAsync(Ct);
        return new TodayPage(response, html, new HtmlParser().ParseDocument(html));
    }

    private static string Topic(TodayPage page) => page.Document.QuerySelector($"{_card} input[name=topic]")!.GetAttribute("value")!;

    private static IReadOnlyList<string> Buttons(TodayPage page) => page.Texts($"{_card} button");

    [Fact]
    public async Task Three_off_topic_ratings_offer_one_step_down_and_the_press_saves_it()
    {
        var list = List(Row("Heat pumps"), Row("Gardens", "low"));
        var reader = await ReaderAsync(list);
        await reader.RateAsync("Heat pumps", 2);
        await reader.RateAsync("heat pumps", 1); // one topic, whatever the case
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();

        var offered = await TodayAsync(client);

        Assert.Equal("Lower “Heat pumps” to medium?", offered.TextOf($"{_card} h2"));
        Assert.Equal(
            "You marked 3 picks under this topic off-topic in the last 30 days.", offered.TextOf($"{_card} p"));
        Assert.Equal(["Change to medium", "Remove topic", "Keep it"], Buttons(offered));

        var after = await PressAsync(client, offered, Topic(offered), "med");

        Assert.Equal([list, List(Row("Heat pumps", "med"), Row("Gardens", "low"))], await reader.VersionsAsync());
        Assert.Equal("“Heat pumps” is now medium. It counts from your next digest. Open your interests", after.TextOf(_notice));
        Assert.Equal(0, after.Count(_card));

        var again = await PressAsync(client, offered, "Heat pumps", "med");

        Assert.Equal(2, (await reader.VersionsAsync()).Count);
        Assert.Equal(after.TextOf(_notice), again.TextOf(_notice));
        var next = await TodayAsync(client);
        Assert.Equal((0, 0), (next.Count(_card), next.Count(_notice)));
    }

    [Fact]
    public async Task A_list_stored_with_a_line_a_save_now_refuses_is_still_offered_tuning()
    {
        var list = List(Row("Heat pumps"), Row("Gardens")).Replace("## Skip or downrank\n", "## Skip or downrank\n- [urgent] Rust\n", StringComparison.Ordinal);
        Assert.NotEmpty(InterestsInput.Check(list).Problems);
        var reader = await ReaderAsync(list);
        await reader.RateAsync("Heat pumps");
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();

        var offered = await TodayAsync(client);
        await PressAsync(client, offered, Topic(offered), "med");

        Assert.Equal(
            list.Replace("- [high] Heat pumps", "- [med] Heat pumps", StringComparison.Ordinal),
            (await reader.VersionsAsync())[^1]);
    }

    [Fact]
    public async Task Keep_it_is_not_asked_again_until_three_newer_ratings()
    {
        var list = List(Row(_energy), Row("Gardens"));
        var reader = await ReaderAsync(list);
        await reader.RateAsync(_energy);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        var offered = await TodayAsync(client);

        var kept = await PressAsync(client, offered, _energy, "keep");

        Assert.Equal((0, 0), (kept.Count(_card), kept.Count(_notice)));
        Assert.Equal([list], await reader.VersionsAsync());
        Assert.Equal(["HOME ENERGY"], await reader.AnswersAsync());
        factory.Clock.Advance(TimeSpan.FromHours(2));
        await reader.RateAsync(_energy, 2, at: _now.AddHours(1));
        Assert.Equal(0, (await TodayAsync(client)).Count(_card));

        await reader.RateAsync(_energy, 1, at: _now.AddHours(1));

        var again = await TodayAsync(client);
        Assert.Contains("You marked 6 picks", again.TextOf(_card), StringComparison.Ordinal);
        // A second answer for one topic replaces the first. The first visit hides the card anyway, the second shows it.
        await PressAsync(client, again, _energy, "keep");
        Assert.Equal(0, (await TodayAsync(client)).Count(_card));
    }

    [Fact]
    public async Task Remove_takes_the_line_and_the_tab_it_leaves_empty_but_never_the_only_topic()
    {
        var other = new InterestsTab("Out", [Row("Gardens")]);
        var document = new InterestsDocument("Me", "", [new InterestsTab("Home", [Row(_energy, "low")]), other], "", "", "");
        var reader = await ReaderAsync(InterestsLayout.Write(document));
        await reader.RateAsync(_energy, weight: PickWeight.Low);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        var offered = await TodayAsync(client);
        Assert.Equal("Remove “Home energy”?", offered.TextOf($"{_card} h2"));
        Assert.Equal(["Remove topic", "Keep it"], Buttons(offered));

        var after = await PressAsync(client, offered, _energy, "remove");

        Assert.Equal(InterestsLayout.Write(document with { Tabs = [other] }), (await reader.VersionsAsync())[^1]);
        Assert.StartsWith("“Home energy” is removed. It counts from your next digest.", after.TextOf(_notice), StringComparison.Ordinal);

        await DigestPageSeed.ResetAsync(db);
        var only = await ReaderAsync(List(Row(_energy)));
        await only.RateAsync(_energy);
        using var second = factory.CreateSignedInClient();
        Assert.Equal(["Change to medium", "Keep it"], Buttons(await TodayAsync(second)));

        await DigestPageSeed.ResetAsync(db);
        var onlyLow = await ReaderAsync(List(Row(_energy, "low")));
        await onlyLow.RateAsync(_energy, weight: PickWeight.Low);
        using var third = factory.CreateSignedInClient();
        Assert.Equal(0, (await TodayAsync(third)).Count(_card));
    }

    [Theory]
    [InlineData("one worth it")]
    [InlineData("third rating undone")]
    [InlineData("third rating shallow")]
    [InlineData("third rating 31 days old")]
    [InlineData("exceptional picks")]
    [InlineData("topic not in the list")]
    [InlineData("topic twice in the list")]
    [InlineData("list opens only as text")]
    [InlineData("name of 501 characters")]
    public async Task There_is_no_card(string why)
    {
        var name = why == "name of 501 characters" ? new string('a', 501) : _energy;
        var list = why switch
        {
            "topic not in the list" => List(Row("Gardens"), Row("Books")),
            "topic twice in the list" => List(Row(_energy), Row("home energy"), Row("Books")),
            "list opens only as text" => $"- [high] {_energy}: x\n- [high] Books: x",
            _ => List(Row(name), Row("Books")),
        };
        var reader = await ReaderAsync(list);
        switch (why)
        {
            case "one worth it":
                await reader.RateAsync(name);
                await reader.RateAsync(name, 1, PickRating.WorthIt);
                break;
            case "third rating undone":
                var ids = await reader.RateAsync(name);
                await reader.Seed.SqlAsync($"UPDATE pick_states SET rating = NULL, reason = NULL, rated_at = NULL WHERE pick_id = {ids[2]}");
                break;
            case "third rating shallow":
                await reader.RateAsync(name, 2);
                await reader.RateAsync(name, 1, reason: RatingReason.Shallow);
                break;
            case "third rating 31 days old":
                await reader.RateAsync(name, 2);
                await reader.RateAsync(name, 1, at: _now.AddDays(-31));
                break;
            case "exceptional picks":
                await reader.RateAsync(name, weight: PickWeight.Exceptional);
                break;
            default:
                await reader.RateAsync(name);
                break;
        }

        var page = await reader.Seed.GetAsync();

        Assert.Equal((0, 0), (page.Count(_card), page.Count(_notice)));
    }

    [Fact]
    public async Task A_topic_lowered_by_hand_starts_again()
    {
        var reader = await ReaderAsync(List(Row(_energy), Row("Books")));
        await reader.RateAsync(_energy);
        await reader.SaveListAsync(List(Row(_energy, "med"), Row("Books")), _now.AddDays(-1));
        Assert.Equal(0, (await reader.Seed.GetAsync()).Count(_card));

        await reader.RateAsync(_energy, weight: PickWeight.Med);

        var page = await reader.Seed.GetAsync();
        Assert.Equal("Lower “Home energy” to low?", page.TextOf($"{_card} h2"));
        Assert.Contains("You marked 3 picks", page.TextOf(_card), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_name_of_500_characters_is_offered_and_its_answer_stored()
    {
        var name = new string('a', 500);
        var reader = await ReaderAsync(List(Row(name), Row("Books")));
        await reader.RateAsync(name);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();

        await PressAsync(client, await TodayAsync(client), name, "keep");

        Assert.Equal([name.ToUpperInvariant()], await reader.AnswersAsync());
    }

    [Theory]
    [InlineData("med")]
    [InlineData("remove")]
    [InlineData("keep")]
    public async Task A_card_that_is_out_of_date_does_nothing(string act)
    {
        var reader = await ReaderAsync(List(Row(_energy), Row("Gardens"), Row("Books")));
        await reader.RateAsync("Gardens", 4);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        // Another topic was lowered first: a press that does nothing must not report that one.
        await PressAsync(client, await TodayAsync(client), "Gardens", "med");
        var ids = await reader.RateAsync(_energy);
        var offered = await TodayAsync(client);
        Assert.Equal(_energy, Topic(offered));
        var versions = await reader.VersionsAsync();
        var answers = await reader.AnswersAsync();
        await reader.Seed.SqlAsync($"UPDATE pick_states SET rating = NULL, reason = NULL, rated_at = NULL WHERE pick_id = {ids[0]}");

        foreach (var topic in new[] { _energy, "Nope" })
        {
            var after = await PressAsync(client, offered, topic, act);

            Assert.Equal(0, after.Count(_notice));
        }

        Assert.Equal(versions, await reader.VersionsAsync());
        Assert.Equal(answers, await reader.AnswersAsync());
    }

    [Fact]
    public async Task An_old_button_does_no_more_than_it_says()
    {
        var reader = await ReaderAsync(List(Row(_energy), Row("Books")));
        await reader.RateAsync(_energy);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        var offered = await TodayAsync(client);
        // In another tab: medium by hand, and three ratings at that weight.
        await reader.SaveListAsync(List(Row(_energy, "med"), Row("Books")), _now.AddDays(-1));
        await reader.RateAsync(_energy, weight: PickWeight.Med);

        var after = await PressAsync(client, offered, _energy, "med");

        Assert.Equal(2, (await reader.VersionsAsync()).Count);
        Assert.Equal("Lower “Home energy” to low?", after.TextOf($"{_card} h2"));
    }

    [Theory]
    [InlineData("<img src=x onerror=alert(1)> \"quotes\" & 'more'")]
    [InlineData("‮gnirts‬ אבג")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task A_hostile_name_stays_text(string name)
    {
        var reader = await ReaderAsync(List(Row(name), Row("Books")));
        await reader.RateAsync(name);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        var offered = await TodayAsync(client);
        Assert.Equal(name, offered.Document.QuerySelector($"{_card} bdi")!.TextContent);
        Assert.Equal(name, Topic(offered));

        var after = await PressAsync(client, offered, name, "med");

        Assert.Equal(name, after.Document.QuerySelector($"{_notice} bdi")!.TextContent);
        // The name is text: nothing of it became an element.
        Assert.Equal(0, offered.Count($"{_card} bdi *, {_card} img, {_card} script"));
        Assert.Equal(0, after.Count($"{_notice} bdi *, {_notice} img, {_notice} script"));
    }

    [Fact]
    public async Task Two_presses_at_the_same_moment_are_one_step()
    {
        var reader = await ReaderAsync(List(Row(_energy), Row("Books")));
        await reader.RateAsync(_energy);
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        var offered = await TodayAsync(client);
        await using var gate = db.NewContext();
        await using var transaction = await gate.Database.BeginTransactionAsync(Ct);
        await gate.Database.ExecuteSqlAsync($"SELECT 1 FROM account FOR UPDATE", Ct);

        var presses = Task.WhenAll(PressAsync(client, offered, _energy, "med"), PressAsync(client, offered, _energy, "med"));
        await using (var watch = db.NewContext())
        {
            while (await watch.Database
                .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'")
                .SingleAsync(Ct) < 2)
            {
                Assert.False(presses.IsCompleted, "The presses never waited.");
                await Task.Delay(10, Ct);
            }
        }

        await transaction.CommitAsync(Ct);
        await presses;

        Assert.Equal(List(Row(_energy, "med"), Row("Books")), Assert.Single((await reader.VersionsAsync()).Skip(1)));
    }

    [Theory]
    [InlineData(1280)]
    [InlineData(390)]
    public async Task A_double_click_is_one_step_and_the_notice_is_in_view(int width)
    {
        var name = new string('w', 200);
        var reader = await ReaderAsync(List(Row(name), Row("Gardens"), Row("Books")));
        await reader.RateAsync(name, 4);
        await reader.RateAsync("Gardens", 3);
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        await page.SetViewportSizeAsync(width, 800);
        await page.GotoAsync("/today");

        await page.GetByRole(AriaRole.Button, new() { Name = "Change to medium" }).DblClickAsync();

        var notice = page.Locator(_notice);
        await Expect(notice).ToContainTextAsync("is now medium.");
        await Expect(notice).ToBeFocusedAsync();
        await Expect(notice).ToBeInViewportAsync();
        await Expect(page.Locator(_card)).ToHaveCountAsync(0);
        Assert.Equal(List(Row(name, "med"), Row("Gardens"), Row("Books")), Assert.Single((await reader.VersionsAsync()).Skip(1)));
        Assert.True(await page.EvaluateAsync<bool>("() => document.documentElement.scrollWidth <= window.innerWidth"));
    }

    // The notice is shorter than the card was, so "Run one now" can move under the finger.
    [Fact]
    public async Task A_second_tap_on_Run_one_now_leaves_the_notice_on_the_page()
    {
        var reader = await ReaderAsync(List(Row(_energy), Row("Books")));
        await reader.RateAsync(_energy);
        await using var session = await browser.OpenAsync(db.ConnectionString);
        var page = session.Page;
        await page.SetViewportSizeAsync(390, 844);
        await page.GotoAsync("/today");
        await page.GetByRole(AriaRole.Button, new() { Name = "Change to medium" }).ClickAsync();
        var notice = page.Locator(_notice);
        await Expect(notice).ToContainTextAsync("is now medium.");
        async Task<int> RunOneNowAsync() => (await page.RunAndWaitForResponseAsync(
            () => page.GetByRole(AriaRole.Button, new() { Name = "Run one now" }).First.ClickAsync(),
            r => r.Url.EndsWith("/digests/run-now", StringComparison.Ordinal))).Status;

        Assert.Equal(204, await RunOneNowAsync()); // the clock has not moved since the page was drawn
        await Expect(notice).ToContainTextAsync("is now medium.");

        session.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(303, await RunOneNowAsync()); // nothing holds the button: a later press goes through
    }
}
