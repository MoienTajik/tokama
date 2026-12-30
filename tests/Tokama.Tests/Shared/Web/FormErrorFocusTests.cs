using System.Globalization;
using System.Net;
using AngleSharp.Html.Parser;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Hosting;
using Tokama.Tests.Features.Schedules;
using Tokama.Tests.Features.Tags;
using Tokama.Tests.Infrastructure;
using static Tokama.Tests.Infrastructure.SignInTestClient;

namespace Tokama.Tests.Shared.Web;

/// <summary>
/// A form that a POST draws again with an error shows the error: the page has one <c>autofocus</c>, on the first
/// marked control, on the group when the error is a group's, or on the notice when neither is. A new form, or a new refusal of one, gets a line here: a page with a POST handler and no line fails the test.
/// </summary>
public sealed class FormErrorFocusTests(TestDb db) : IClassFixture<TestDb>
{

    /// <summary>The wrapper of a notice.</summary>
    private const string _notice = "[tabindex='-1']:has(> .notice)";

    /// <summary>The first control the page marks.</summary>
    private const string _marked = "[aria-invalid='true']";

    /// <summary>The groups of the schedule page, which take the focus for an error of their own.</summary>
    private const string _days = "fieldset[tabindex='-1'][aria-describedby='schedules-days-error']";

    private const string _times = "fieldset[tabindex='-1'][aria-describedby='schedules-times-error']";

    /// <summary>
    /// Pages whose POST never draws its form again with an error: it redirects, answers with a status code, or draws a
    /// page of its own. Every other page with a POST handler needs a case in this test.
    /// </summary>
    private static readonly Type[] _drawNoRefusal =
    [
        typeof(Tokama.Features.Books.BooksModel),
        typeof(Tokama.Features.Books.NextBookModel),
        typeof(Tokama.Features.Interests.PickQuiz.CheckModel),
        typeof(Tokama.Features.Notifications.IndexModel),
        typeof(Tokama.Features.Saves.ArchiveModel),
        typeof(Tokama.Features.Saves.IndexModel),
        typeof(Tokama.Features.Updates.AboutModel),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_form_drawn_again_with_an_error_has_its_one_focus_on_the_error()
    {
        await using var factory = new TokamaWebFactory(
            db.ConnectionString,
            new Dictionary<string, string?> { ["Feeds:Max"] = "1", ["Saves:MaxTokens"] = "1" },
            testServices: TestTags.Catalog([TestTags.Tag("sea", "Sea"), TestTags.Tag("hill", "Hill")]));

        using var reader = factory.CreateSignedInClient();
        var failures = new List<string>();

        var covered = new HashSet<Type>();

        async Task CheckAsync<TPage>(string name, Task<HttpResponseMessage> post, string expected)
            where TPage : PageModel
        {
            covered.Add(typeof(TPage));
            using var response = await post;
            if (response.StatusCode != HttpStatusCode.OK)
            {
                failures.Add($"{name}: {(int)response.StatusCode}");
                return;
            }

            Check(name, await response.Content.ReadAsStringAsync(Ct), expected);
        }

        void Check(string name, string html, string expected)
        {
            var page = new HtmlParser().ParseDocument(html);
            var focused = page.QuerySelectorAll("[autofocus]").ToList();
            var marked = page.QuerySelector(_marked);
            if (expected == _notice && (marked is not null || page.QuerySelector("fieldset[tabindex]") is not null))
            {
                failures.Add($"{name}: the notice has the focus, and a control is marked");
            }

            // A marked control is named by its id: it must also be the first marked one.
            if (expected.StartsWith('#') && expected != "#interests-problems" && marked != page.QuerySelector(expected))
            {
                failures.Add($"{name}: {expected} is not the first marked control");
            }

            if (focused.Count != 1 || focused[0] != page.QuerySelector(expected))
            {
                failures.Add($"{name}: autofocus is on [{string.Join(" | ", focused.Select(f => f.OuterHtml.Split('\n')[0]))}], not on {expected}");
            }
        }

        // A page that nothing was posted to has no focus of its own.
        async Task<string> GetAsync(HttpClient client, string page)
        {
            var html = await client.GetStringAsync(page, Ct);
            if (new HtmlParser().ParseDocument(html).QuerySelector("[autofocus]") is not null)
            {
                failures.Add($"GET {page}: has autofocus");
            }

            return html;
        }

        async Task<HttpResponseMessage> PostAsync(HttpClient client, string page, string target, params (string, string)[] fields) =>
            await PostFormAsync(client, target, await GetAsync(client, page), fields);

        // A multipart form with the token and no file.
        async Task<HttpResponseMessage> UploadAsync(HttpClient client, string page)
        {
            using var form = new MultipartFormDataContent
            {
                { new StringContent(Token(await GetAsync(client, page))), "__RequestVerificationToken" },
            };
            return await client.PostAsync(page, form, Ct);
        }

        Task<HttpResponseMessage> KeyAsync() => PostAsync(reader, "/settings/api-key", "/settings/api-key?handler=Save", ("key", "not a key"));
        await CheckAsync<Tokama.Features.ApiKeys.IndexModel>("API key, refused", KeyAsync(), "#key");
        await CheckAsync<Tokama.Features.Feeds.IndexModel>("Feeds, not an address", PostAsync(reader, "/feeds", "/feeds", ("url", "not an address")), "#feed-url");
        await CheckAsync<Tokama.Features.Feeds.ImportModel>("Feeds import, no file", UploadAsync(reader, "/feeds/import"), "#opml");

        Task<HttpResponseMessage> ScheduleAsync(string days, string[] times, string zone) =>
            PostAsync(reader, "/settings/schedule", "/settings/schedule", ScheduleSession.Form(days, times, zone));
        await CheckAsync<Tokama.Features.Schedules.IndexModel>("Schedule, times and zone", ScheduleAsync("1", ["07:00", "07:30"], "Mars/Olympus"), _marked);
        await CheckAsync<Tokama.Features.Schedules.IndexModel>("Schedule, zone", ScheduleAsync("1", ["07:00"], "Mars/Olympus"), "#schedules-tz");
        await CheckAsync<Tokama.Features.Schedules.IndexModel>("Schedule, a later time", ScheduleAsync("1", ["07:00", "09:00", "09:30"], "Europe/Amsterdam"), _marked);
        await CheckAsync<Tokama.Features.Schedules.IndexModel>("Schedule, days", ScheduleAsync("", ["07:00"], "Europe/Amsterdam"), _days);
        await CheckAsync<Tokama.Features.Schedules.IndexModel>("Schedule, days and a time", ScheduleAsync("", ["07:00", "07:30"], "Europe/Amsterdam"), _days);
        await CheckAsync<Tokama.Features.Schedules.IndexModel>("Schedule, too many times", ScheduleAsync("1", ["01:00", "03:00", "05:00", "07:00", "09:00"], "Europe/Amsterdam"), _times);

        (await PostAsync(reader, "/settings/book", "/settings/book", ("on", "1"))).Dispose();
        await CheckAsync<Tokama.Features.Books.IndexModel>(
            "Book, no time", PostAsync(reader, "/settings/book", "/settings/book", ("day", "7"), ("time", ""), ("minimum", "5")), "#book-time");

        // Interests focuses its notice also when fields are marked: the notice says how many.
        await CheckAsync<Tokama.Features.Interests.IndexModel>(
            "Interests, form",
            PostAsync(reader, "/interests", "/interests", ("view", "form"), ("base", "0"), ("tabs[0].label", "Home"), ("tabs[0].topics[0].details", "x")),
            "#interests-problems");
        await CheckAsync<Tokama.Features.Interests.IndexModel>("Interests, text", PostAsync(reader, "/interests", "/interests", ("view", "text"), ("base", "0"), ("text", "")), "#interests-problems");

        await CheckAsync<Tokama.Features.Tags.IndexModel>("Tags, over the cap", PostAsync(reader, "/feeds/tags", "/feeds/tags", ("keys", "sea"), ("keys", "hill")), _notice);

        // A feed of a chosen tag, added when the reader's one place is taken by another feed.
        async Task ForgetFeedsAsync()
        {
            await using var context = db.NewContext();
            await context.Subscriptions.ExecuteDeleteAsync(Ct);
            await context.ChosenTags.ExecuteDeleteAsync(Ct);
        }

        await ForgetFeedsAsync();
        (await PostAsync(reader, "/feeds/tags", "/feeds/tags", ("keys", "sea"))).Dispose();
        await using (var context = db.NewContext())
        {
            await context.Subscriptions.ExecuteDeleteAsync(Ct);
            var other = new Feed { Url = "https://taken.example/feed", NextFetchAt = factory.Clock.GetUtcNow(), CreatedAt = factory.Clock.GetUtcNow() };
            context.Feeds.Add(other);
            await context.SaveChangesAsync(Ct);
            context.Subscriptions.Add(new Subscription { FeedId = other.Id, CreatedAt = factory.Clock.GetUtcNow() });
            await context.SaveChangesAsync(Ct);
        }

        await CheckAsync<Tokama.Features.Tags.TagModel>(
            "Tag, over the cap", PostAsync(reader, "/feeds", "/feeds/tags/sea?handler=add", ("feed", "https://sea.example/feed")), _notice);
        await ForgetFeedsAsync();

        var own = await OwnFeedAsync(reader, factory.Clock.GetUtcNow());

        using (var removed = await PostFormAsync(reader, "/feeds?handler=remove", await reader.GetStringAsync("/feeds", Ct), ("feedId", own.ToString(CultureInfo.InvariantCulture))))
        {
            // The client followed the redirect to the page that offers Undo.
            var page = new HtmlParser().ParseDocument(await removed.Content.ReadAsStringAsync(Ct));
            var undo = page.QuerySelector("input[name=token]")!.GetAttribute("value")!;
            factory.Clock.Advance(TimeSpan.FromHours(1));
            await CheckAsync<Tokama.Features.Feeds.IndexModel>("Feeds, too late to undo", PostAsync(reader, "/feeds", "/feeds?handler=undo", ("token", undo)), _notice);
        }

        // The last place is taken after the page was drawn.
        var extension = await GetAsync(reader, "/settings/extension");
        await UsedBrowserAsync(reader, factory.Clock.GetUtcNow());
        await CheckAsync<Tokama.Features.Saves.ExtensionModel>("Extension, the last place taken", PostFormAsync(reader, "/settings/extension?handler=connect", extension), "p.page__note[tabindex='-1']");
        // The password page, of the same reader. Its wrong password takes one of the five tries of the address.
        await CheckAsync<Tokama.Features.Auth.Account.IndexModel>("Account, a short new password", PostAsync(reader, "/settings/account", "/settings/account", ("current", "x"), ("new", "short")), "#new");
        await CheckAsync<Tokama.Features.Auth.Account.IndexModel>("Account, wrong current password", PostAsync(reader, "/settings/account", "/settings/account", ("current", "not the password"), ("new", "a new long password")), "#current");
        // The two forms of a visitor who is not signed in. Setup is open only without a password.
        using var visitor = factory.CreateClient();
        await CheckAsync<Tokama.Features.Auth.SignInModel>("Sign-in, wrong password", PostAsync(visitor, "/signin", "/signin", ("password", "not the password")), "#password");
        // Two tries are taken. The fifth is the last, and a paused page has no form of its own to post.
        var signInPage = await GetAsync(visitor, "/signin");
        for (var i = 0; i < 3; i++)
        {
            using var wrong = await PostFormAsync(visitor, "/signin", signInPage, ("password", "not the password"));
            Assert.Equal(HttpStatusCode.OK, wrong.StatusCode);
        }

        using (var paused = await PostFormAsync(visitor, "/signin", signInPage, ("password", "not the password")))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, paused.StatusCode);
            Check("Sign-in, paused", await paused.Content.ReadAsStringAsync(Ct), _notice);
        }

        using (var none = await PostAsync(reader, "/settings/account", "/settings/account", ("current", "not the password"), ("new", "a new long password")))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, none.StatusCode);
            Check("Account, no tries left", await none.Content.ReadAsStringAsync(Ct), "#current");
        }

        await using (var context = db.NewContext())
        {
            await TestAccount.SetAsync(context, null);
        }

        await CheckAsync<Tokama.Features.Auth.SetupModel>("Setup, a short password", PostAsync(visitor, "/setup", "/setup", ("password", "short")), "#password");

        // A page that is new and in no case above, and not excused, fails here by name.
        failures.AddRange(typeof(IFeature).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(PageModel)) && t.GetMethods().Any(m => m.Name.StartsWith("OnPost", StringComparison.Ordinal)))
            .Except(covered)
            .Except(_drawNoRefusal)
            .Select(t => $"{t.FullName}: has a POST handler and no case here. Add a case for each refusal, or add the page to {nameof(_drawNoRefusal)}."));

        Assert.True(failures.Count == 0, string.Join('\n', failures));
    }

    private async Task<long> OwnFeedAsync(HttpClient reader, DateTimeOffset now)
    {
        await using var context = db.NewContext();
        var feed = new Feed { Url = "https://own.example/feed", NextFetchAt = now, CreatedAt = now };
        context.Feeds.Add(feed);
        await context.SaveChangesAsync(Ct);
        context.Subscriptions.Add(new Subscription { FeedId = feed.Id, CreatedAt = now });
        await context.SaveChangesAsync(Ct);
        return feed.Id;
    }

    /// <summary>A browser that has saved once: it takes a place.</summary>
    private async Task UsedBrowserAsync(HttpClient reader, DateTimeOffset now)
    {
        await using var context = db.NewContext();
        var stamp = (await context.Accounts.Select(a => a.SessionStamp).SingleAsync(Ct))!;
        context.ExtensionTokens.Add(new ExtensionToken
        {
            TokenHash = new byte[32],
            SessionStamp = stamp,
            CreatedAt = now,
            ConnectedAt = now,
            LastUsedAt = now,
        });
        await context.SaveChangesAsync(Ct);
    }

}
