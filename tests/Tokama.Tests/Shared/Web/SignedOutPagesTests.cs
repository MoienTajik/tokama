using System.Net;
using Tokama.Features.Books.Epub;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.ApiKeys;
using Tokama.Tests.Features.Books;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Features.Saves;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Web;

/// <summary>The owner's data is in the database whether or not the request has a session.</summary>
public sealed class SignedOutPagesTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly string[] _owners = ["LEAK-feed", "LEAK-pick", "LEAK-save", "LEAK-book", "zq7x"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_without_a_session_shows_nothing_of_the_owner()
    {
        await SeedAsync();
        await using var factory = new TokamaWebFactory(db.ConnectionString, clockStart: DigestPageSeed.Now);
        using var owner = factory.CreateSignedInClient();
        using var stranger = factory.CreateSignInClient();

        // Each text is on a page of the owner, so that the pages below have something to show.
        var theirs = string.Empty;
        foreach (var path in new[] { "/feeds", "/today", "/saved", "/saved/books", "/settings/api-key" })
        {
            theirs += await owner.GetStringAsync(path, Ct);
        }

        Assert.All(_owners, text => Assert.Contains(text, theirs, StringComparison.Ordinal));
        await AssertShowsNothingAsync(stranger, "/signin", "/no-such-page", "/error", "/error/403");

        await using (var context = db.NewContext())
        {
            await TestAccount.RemovePasswordAsync(context);
        }

        await AssertShowsNothingAsync(stranger, "/setup");
    }

    private static async Task AssertShowsNothingAsync(HttpClient stranger, params string[] paths)
    {
        foreach (var path in paths)
        {
            using var response = await stranger.GetAsync(path, Ct);
            var html = await response.Content.ReadAsStringAsync(Ct);

            // A page, not a redirect or an empty answer.
            Assert.NotEqual(HttpStatusCode.Redirect, response.StatusCode);
            Assert.Contains("<main", html, StringComparison.Ordinal);
            Assert.All(_owners, text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        }
    }

    private async Task SeedAsync()
    {
        var reader = await DigestPageSeed.CreateAsync(db);
        await reader.FeedAsync("LEAK-feed");
        await reader.PickAsync(await reader.DigestAsync(), 1, "LEAK-pick");
        await SavesPageKit.SeedAsync(db, "LEAK-save", DigestPageSeed.Now.AddDays(-1));
        await ApiKeyRows.SeedAsync(db, "made-up-key-zq7x");

        await using var context = db.NewContext();
        context.Books.Add(new Book
        {
            UserId = reader.UserId,
            Status = BookStatus.Ready,
            DueAt = DigestPageSeed.Now,
            BookDate = new DateOnly(2026, 12, 20),
            CreatedAt = DigestPageSeed.Now,
            ReadyAt = DigestPageSeed.Now,
            Title = "LEAK-book",
            Cover = BookFiles.Covers[0].Name,
            Content = EpubFileTests.Example(),
            Attempts = 1,
        });
        await context.SaveChangesAsync(Ct);
    }
}
