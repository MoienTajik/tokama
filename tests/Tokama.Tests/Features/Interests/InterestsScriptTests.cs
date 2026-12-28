using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using Tokama.Features.Tags;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.Tags;
using Tokama.Tests.Infrastructure;
using static Microsoft.Playwright.Assertions;

namespace Tokama.Tests.Features.Interests;

/// <summary>The page's script in a real browser: leaving with text that is not saved asks first.</summary>
public sealed class InterestsScriptTests(TestDb db, BrowserFixture browser, DatabaseFixture databases) : IClassFixture<TestDb>, IClassFixture<BrowserFixture>
{
    private const string _typed = "### Garden\n- [high] Tomatoes: what to sow, and when";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A reader with two saved versions, so that "Restore previous" shows.</summary>

    private async Task SaveElsewhereAsync()
    {
        await using var context = db.NewContext();
        context.Interests.Add(new Interest { Text = "### Home\n- [high] Elsewhere: x", SavedAt = DateTimeOffset.UnixEpoch.AddDays(2) });
        await context.SaveChangesAsync(Ct);
    }

    /// <summary>A tag of the list that ships, one the lists of these tests have no heading for.</summary>
    private static readonly CatalogTag _starter = TagCatalog.Embedded().Tags.First(t => t.Label != "Home" && t.Topics.Length > 0);

    private async Task<BrowserSession> OpenAsync(bool followsTag = false)
    {
        await using var context = db.NewContext();
        context.Interests.AddRange(
            new Interest { Text = "### Home\n- [high] Old: x", SavedAt = DateTimeOffset.UnixEpoch },
            new Interest { Text = "### Home\n- [high] New: x", SavedAt = DateTimeOffset.UnixEpoch.AddDays(1) });
        await context.SaveChangesAsync(Ct);
        if (followsTag && !await context.ChosenTags.AnyAsync(Ct))
        {
            await TestTags.ChooseAsync(db, _starter.Key);
        }

        var session = await browser.OpenAsync(db.ConnectionString);
        await session.Page.GotoAsync("/interests");
        return session;
    }

    private static ILocator Box(IPage page) => page.Locator("#interests-text");

    private static ILocator FeedsLink(IPage page) => page.GetByRole(AriaRole.Link, new() { Name = "Feeds", Exact = true });

    /// <summary>
    /// A button that sends the form. The script asks the server first, so the click returns before the next page is
    /// there, and that page shows its content before its deferred script has run: only its load says the script is on.
    /// </summary>
    private static async Task ClickToNextPageAsync(IPage page, ILocator button)
    {
        var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Loaded(object? sender, IPage next) => loaded.TrySetResult();
        page.Load += Loaded;

        await button.ClickAsync();

        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        page.Load -= Loaded;
    }

    /// <summary>Does <paramref name="leave"/>, and stays when the browser asks.</summary>
    private static async Task AssertAsksAsync(IPage page, Func<Task> leave, ILocator? field = null)
    {
        field ??= Box(page);
        var asked = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        async void Stay(object? sender, IDialog dialog)
        {
            var type = dialog.Type;
            await dialog.DismissAsync();
            asked.TrySetResult(type);
        }

        page.Dialog += Stay;
        var text = await field.InputValueAsync();

        await leave();

        Assert.Equal("beforeunload", await asked.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        page.Dialog -= Stay;
        await Expect(field).ToHaveValueAsync(text);
    }

    private static async Task AssertLeavesAsync(IPage page)
    {
        var dialogs = new List<string>();
        page.Dialog += async (_, dialog) =>
        {
            dialogs.Add(dialog.Type);
            await dialog.DismissAsync();
        };

        await FeedsLink(page).ClickAsync();

        await page.WaitForURLAsync("**/feeds");
        Assert.Empty(dialogs);
    }

    [Theory]
    [InlineData("link")]
    [InlineData("theme")]
    public async Task Leaving_with_typed_text_asks_and_staying_keeps_it(string way)
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);

        await AssertAsksAsync(page, async () =>
        {
            if (way == "theme")
            {
                await page.Locator(".appearance__toggle").ClickAsync();
                await page.Locator(".appearance__item").Last.ClickAsync();
            }
            else
            {
                await FeedsLink(page).ClickAsync();
            }
        });
    }

    [Fact]
    public async Task Restore_with_typed_text_asks_on_the_page_and_leaving_after_that_asks()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        var dialogs = new List<string>();
        async void Count(object? sender, IDialog dialog)
        {
            dialogs.Add(dialog.Type);
            await dialog.AcceptAsync();
        }

        page.Dialog += Count;
        await Box(page).FillAsync(_typed);

        await ClickToNextPageAsync(page, page.GetByRole(AriaRole.Button, new() { Name = "Restore previous" }));
        await Expect(page.GetByText("You have changes that aren’t saved.")).ToBeVisibleAsync();
        page.Dialog -= Count;

        Assert.Empty(dialogs);
        await Expect(Box(page)).ToHaveValueAsync(_typed);
        await AssertAsksAsync(page, () => FeedsLink(page).ClickAsync());
    }

    /// <summary>
    /// The second click of a double click can land on the button of the page that asks. Playwright's own double click
    /// sends both clicks to the old page, and where the button ends up depends on the layout, so the second click is
    /// made here on that button, as soon as the question is there. The host's clock stands still meanwhile, so a busy
    /// machine cannot make the second click late.
    /// </summary>
    [Theory]
    [InlineData("Restore previous", "You have changes that aren’t saved.")]
    [InlineData("Save", "This list changed while you had it open.")]
    public async Task A_double_click_does_not_answer_the_question_it_brought(string button, string question)
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);
        if (button == "Save")
        {
            await SaveElsewhereAsync();
        }

        var target = page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true });
        await ClickToNextPageAsync(page, target);
        await Expect(page.GetByText(question)).ToBeVisibleAsync();

        await page.RunAndWaitForResponseAsync(() => target.ClickAsync(), r => r.Request.Method == "POST");

        await Expect(page.GetByText(question)).ToBeVisibleAsync();
        await Expect(Box(page)).ToHaveValueAsync(_typed);
        await using var context = db.NewContext();
        // This reader's rows only: other tests of the class save the same text in the same database.
        Assert.DoesNotContain(context.Interests, i => i.Text == _typed);
    }

    /// <summary>
    /// The question to the server before each send takes time. On a slow line that time alone would be longer than the
    /// rules that tell a double click from an answer, so it must not count.
    /// </summary>
    [Theory]
    [InlineData("Restore previous", "You have changes that aren’t saved.")]
    [InlineData("Save", "This list changed while you had it open.")]
    public async Task A_slow_line_does_not_turn_a_double_click_into_an_answer(string button, string question)
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);
        if (button == "Save")
        {
            await SaveElsewhereAsync();
        }

        var target = page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true });
        await ClickToNextPageAsync(page, target);
        await Expect(page.GetByText(question)).ToBeVisibleAsync();
        await page.RouteAsync("**/api/interests/session", async route =>
        {
            await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            session.Clock.Advance(TimeSpan.FromSeconds(2));
            await route.ContinueAsync();
        });

        await page.RunAndWaitForResponseAsync(() => target.ClickAsync(), r => r.Request.Method == "POST");

        await Expect(page.GetByText(question)).ToBeVisibleAsync();
        await using var context = db.NewContext();
        Assert.DoesNotContain(context.Interests, i => i.Text == _typed);
    }

    /// <summary>A real sign-in and its cookie: the way out the notice names has to work, antiforgery token and all.</summary>
    [Theory]
    [InlineData("text", "Save")]
    [InlineData("form", "Add topic")]
    public async Task A_signed_out_reader_keeps_what_is_typed_and_saves_after_signing_in_again(string view, string button)
    {
        // A database of its own: the password signs in the first user, and the other tests of this class have theirs.
        await using var own = new TestDb(databases);
        await own.InitializeAsync();

        await using var session = await browser.OpenSignedOutAsync(own.ConnectionString, "Europe/Berlin");
        var page = session.Page;
        await SignInByFormAsync(page);
        await page.GotoAsync("/interests");
        if (view == "text")
        {
            await ClickToNextPageAsync(page, page.GetByRole(AriaRole.Button, new() { Name = "Edit as text" }));
        }

        var field = view == "text" ? Box(page) : page.Locator("#about");
        var typed = view == "text" ? _typed : "I grow tomatoes.";
        await field.FillAsync(typed);
        var address = page.Url;
        var sent = 0;
        page.Request += (_, request) => sent += request.Method == "POST" ? 1 : 0;
        await session.Context.ClearCookiesAsync(new() { Name = "__Host-tokama" });

        var target = page.GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).First;
        await target.ClickAsync();

        await Expect(page.Locator("[data-held=signed-out]")).ToBeFocusedAsync();
        await Expect(page.Locator("[data-held=unreachable]")).ToBeHiddenAsync();
        await Expect(field).ToHaveValueAsync(typed);
        Assert.Equal((address, 0), (page.Url, sent));
        Assert.True(await page.EvaluateAsync<bool>("() => !window.dispatchEvent(new Event('beforeunload', { cancelable: true }))"));

        var other = await session.Context.NewPageAsync();
        await SignInByFormAsync(other);
        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

        await Expect(page.GetByText("Saved. Tokama read")).ToBeVisibleAsync();
        await Expect(field).ToHaveValueAsync(typed);
    }

    [Fact]
    public async Task Nothing_is_sent_while_the_server_cannot_be_reached()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);
        var sent = 0;
        page.Request += (_, request) => sent += request.Method == "POST" ? 1 : 0;
        await page.RouteAsync("**/api/interests/session", route => route.AbortAsync());

        await page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();

        await Expect(page.Locator("[data-held=unreachable]")).ToBeFocusedAsync();
        await Expect(page.Locator("[data-held=signed-out]")).ToBeHiddenAsync();
        await Expect(Box(page)).ToHaveValueAsync(_typed);
        Assert.Equal(0, sent);
    }

    private static async Task SignInByFormAsync(IPage page)
    {
        await page.GotoAsync("/signin");
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(TestAccount.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await page.WaitForURLAsync(url => !url.Contains("/signin", StringComparison.Ordinal));
    }

    private static ILocator SaveButton(IPage page) => page.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });

    /// <summary>Keeps every question to the server open until the test answers it, and counts them.</summary>
    private static async Task<ChannelReader<IRoute>> HoldQuestionsAsync(IPage page)
    {
        var held = Channel.CreateUnbounded<IRoute>();
        await page.RouteAsync("**/api/interests/session", route => held.Writer.TryWrite(route));
        return held.Reader;
    }

    private static async Task<IRoute> NextAsync(ChannelReader<IRoute> questions) =>
        await questions.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(30), Ct);

    [Fact]
    public async Task One_press_is_one_question_and_one_send()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);
        var questions = await HoldQuestionsAsync(page);
        var sent = 0;
        page.Request += (_, request) => sent += request.Method == "POST" ? 1 : 0;

        await SaveButton(page).ClickAsync();
        await SaveButton(page).ClickAsync();
        var question = await NextAsync(questions);
        await page.RunAndWaitForResponseAsync(() => question.ContinueAsync(), r => r.Request.Method == "POST");

        await Expect(page.GetByText("Saved. Tokama read")).ToBeVisibleAsync();
        Assert.Equal((0, 1), (questions.Count, sent));
    }

    /// <summary>
    /// WebKit ends a question asked while the form is on its way; here the test ends it. Playwright cannot reach into a
    /// page that is on its way elsewhere, so the page makes both presses itself and says what it shows.
    /// </summary>
    [Fact]
    public async Task A_second_press_while_the_form_is_on_its_way_shows_no_notice()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);
        var questions = 0;
        await page.RouteAsync("**/api/interests/session", route => ++questions == 1 ? route.ContinueAsync() : route.AbortAsync());
        var posted = new TaskCompletionSource<IRoute>(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/interests", route =>
        {
            if (route.Request.Method != "POST")
            {
                return route.ContinueAsync();
            }

            posted.TrySetResult(route);
            return Task.CompletedTask;
        });
        var shown = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        page.Console += (_, message) =>
        {
            if (message.Text.StartsWith("second press:", StringComparison.Ordinal))
            {
                shown.TrySetResult(message.Text);
            }
        };

        await page.EvaluateAsync("""
            () => {
              const form = document.getElementById('interests-form');
              const save = document.querySelector('.interests__actions button');
              let presses = 0;
              const original = window.fetch;
              window.fetch = (...args) => {
                const mine = ++presses;
                return original(...args).finally(() => setTimeout(() => {
                  if (mine === 2) console.log('second press: notice hidden ' + form.querySelector('[data-held=unreachable]').hidden);
                }));
              };
              // The submit that nothing stops is the send: press again while it is on its way.
              let again = false;
              form.addEventListener('submit', (ev) => {
                if (ev.defaultPrevented || again) return;
                again = true;
                setTimeout(() => save.click(), 100);
              });
              setTimeout(() => save.click());
            }
            """);

        var post = await posted.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        Assert.Equal("second press: notice hidden true", await shown.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct));
        await post.ContinueAsync();
        await Expect(page.GetByText("Saved. Tokama read")).ToBeVisibleAsync();
    }

    /// <summary>
    /// A page that the browser keeps for Back still has its open question. The test browser keeps no page, so the two
    /// events of leaving and coming back are raised here.
    /// </summary>
    [Fact]
    public async Task An_answer_that_arrives_after_the_reader_left_sends_nothing()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);
        var questions = await HoldQuestionsAsync(page);
        var sent = 0;
        page.Request += (_, request) => sent += request.Method == "POST" ? 1 : 0;
        await SaveButton(page).ClickAsync();
        await page.EvaluateAsync("""
            () => {
              window.dispatchEvent(new PageTransitionEvent('pagehide', { persisted: true }));
              window.dispatchEvent(new PageTransitionEvent('pageshow', { persisted: true }));
            }
            """);

        var left = await NextAsync(questions);
        await page.RunAndWaitForRequestFinishedAsync(() => left.ContinueAsync());

        Assert.Equal(0, sent);
        // The page starts fresh: the next press asks again and sends.
        await SaveButton(page).ClickAsync();
        var second = await NextAsync(questions);
        await page.RunAndWaitForResponseAsync(() => second.ContinueAsync(), r => r.Request.Method == "POST");
        await Expect(page.GetByText("Saved. Tokama read")).ToBeVisibleAsync();
        Assert.Equal(1, sent);
    }

    [Fact]
    public async Task A_question_without_an_answer_ends_after_10_seconds_and_the_buttons_work_again()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);
        var questions = await HoldQuestionsAsync(page);
        await SaveButton(page).ClickAsync();
        await NextAsync(questions); // and never answered

        await Expect(page.Locator("[data-held=unreachable]")).ToBeVisibleAsync(new() { Timeout = 30_000 });

        await SaveButton(page).ClickAsync();
        var second = await NextAsync(questions);
        await page.RunAndWaitForResponseAsync(() => second.ContinueAsync(), r => r.Request.Method == "POST");
        await Expect(page.GetByText("Saved. Tokama read")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Saving_does_not_ask_and_nothing_is_left_to_lose()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        var dialogs = new List<string>();
        page.Dialog += async (_, dialog) =>
        {
            dialogs.Add(dialog.Type);
            await dialog.AcceptAsync();
        };
        await Box(page).FillAsync(_typed);

        await ClickToNextPageAsync(page, SaveButton(page));
        await Expect(page.Locator(".interests__result")).ToBeVisibleAsync();
        await FeedsLink(page).ClickAsync();
        await page.WaitForURLAsync("**/feeds");

        Assert.Empty(dialogs);
    }

    [Fact]
    public async Task A_text_with_a_problem_is_unsaved_before_the_reader_types()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync("no topics here");
        await ClickToNextPageAsync(page, SaveButton(page));
        await Expect(page.Locator("#interests-problems")).ToBeVisibleAsync();

        await AssertAsksAsync(page, () => FeedsLink(page).ClickAsync());
    }

    [Fact]
    public async Task Adding_a_tags_topics_does_not_ask_and_leaving_afterwards_does()
    {
        await using var session = await OpenAsync(followsTag: true);
        var page = session.Page;
        var dialogs = new List<string>();
        async void Count(object? sender, IDialog dialog)
        {
            dialogs.Add(dialog.Type);
            await dialog.AcceptAsync();
        }

        page.Dialog += Count;
        await Box(page).FillAsync(_typed);

        await ClickToNextPageAsync(page, page.GetByRole(AriaRole.Button, new() { Name = "Add " + _starter.Label }));
        await Expect(page.Locator(".interests__result")).ToBeVisibleAsync();
        page.Dialog -= Count;

        Assert.Empty(dialogs);
        await AssertAsksAsync(page, () => FeedsLink(page).ClickAsync());
    }

    /// <summary>A reader with no saved list gets the form.</summary>
    private async Task<BrowserSession> OpenFormAsync()
    {
        return await browser.OpenAsync(db.ConnectionString);
    }

    /// <summary>The script is deferred: on a slow line the reader is faster than it.</summary>
    [Theory]
    [InlineData("text")]
    [InlineData("form")]
    public async Task A_change_made_before_the_script_arrives_is_unsaved(string view)
    {
        await using var session = view == "text" ? await OpenAsync() : await OpenFormAsync();
        var page = session.Page;
        var arrives = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await page.RouteAsync("**/interests.js", async route =>
        {
            await arrives.Task;
            await route.ContinueAsync();
        });
        await page.GotoAsync("/interests", new() { WaitUntil = WaitUntilState.Commit });
        var field = view == "text" ? Box(page) : page.Locator("#tab-1-topic-1-weight");
        if (view == "text")
        {
            await field.FillAsync(_typed);
        }
        else
        {
            await field.SelectOptionAsync("low");
        }

        arrives.SetResult();
        await page.WaitForLoadStateAsync();

        await AssertAsksAsync(page, () => FeedsLink(page).ClickAsync(), field);
    }

    [Fact]
    public async Task An_unchanged_form_does_not_ask()
    {
        await using var session = await OpenFormAsync();
        await session.Page.GotoAsync("/interests");

        await AssertLeavesAsync(session.Page);
    }

    /// <summary>Back loads the page again, and the browser puts the typed text back without an input event.</summary>
    [Fact]
    public async Task Text_that_comes_back_after_Back_is_unsaved()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await Box(page).FillAsync(_typed);
        async void Leave(object? sender, IDialog dialog) => await dialog.AcceptAsync();
        page.Dialog += Leave;
        await FeedsLink(page).ClickAsync();
        await page.WaitForURLAsync("**/feeds");
        page.Dialog -= Leave;

        await page.GoBackAsync();

        await Expect(Box(page)).ToHaveValueAsync(_typed);
        await AssertAsksAsync(page, () => FeedsLink(page).ClickAsync());
    }

    [Fact]
    public async Task An_unchanged_page_does_not_ask_after_Back()
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        await FeedsLink(page).ClickAsync();
        await page.WaitForURLAsync("**/feeds");

        await page.GoBackAsync();

        await AssertLeavesAsync(page);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // typed, then undone by hand
    public async Task An_unchanged_text_does_not_ask(bool typed)
    {
        await using var session = await OpenAsync();
        var page = session.Page;
        if (typed)
        {
            await Box(page).PressAsync("x");
            await Box(page).PressAsync("Backspace");
        }

        await AssertLeavesAsync(page);
    }
}
