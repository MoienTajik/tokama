using System.Globalization;
using System.Net;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Pruning;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Versioning;
using Tokama.Tests.Architecture;
using Tokama.Tests.Features.DigestPage;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Pruning;

/// <summary>The line on Today while nightly copies don't work. "Today" is 21 December 2026.</summary>
[UnsupportedOSPlatform("windows")]
public sealed partial class CopyLineTests(TestDb db) : IClassFixture<TestDb>, IDisposable
{
    private const string _help = SourceRepo.Url + "/blob/main/docs/backup.md#when-the-nightly-copy-fails";
    private const UnixFileMode _open = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Backups => Path.Combine(TestDataFolder.For(db.ConnectionString), "backups");

    public void Dispose()
    {
        if (Directory.Exists(Backups))
        {
            File.SetUnixFileMode(Backups, _open);
            Directory.Delete(Backups, recursive: true);
        }
    }

    // A copy three days old is still fine; on the fourth day the line shows. A day begins at 03:00 UTC, when the copy is
    // due: at 01:00 it is still the day before.
    [Theory]
    [InlineData("2026-12-21T12:00:00Z", "2026-12-21", null)]
    [InlineData("2026-12-21T12:00:00Z", "2026-12-18", null)]
    [InlineData("2026-12-21T12:00:00Z", "2026-12-17", "No nightly copy of your data since 17 December. What you can do")]
    [InlineData("2026-12-22T01:00:00Z", "2026-12-18", null)]
    [InlineData("2026-12-22T03:00:00Z", "2026-12-18", "No nightly copy of your data since 18 December. What you can do")]
    public async Task The_line_shows_when_the_newest_copy_is_more_than_three_days_old(string now, string newest, string? line)
    {
        await ArrangeAsync(dataDaysAgo: 30, digest: true);
        Copy(newest);
        await using var factory = Factory(_ => throw new IOException(), DateTimeOffset.Parse(now, CultureInfo.InvariantCulture));
        using var client = factory.CreateSignedInClient();

        await FailNightAsync(factory, fails: newest != "2026-12-21");

        Assert.Equal(line is null ? [] : [line], await LinesAsync(client));
    }

    // After a sleep the copy is old until the next try, a few minutes later. Nothing is broken then.
    [Fact]
    public async Task An_old_copy_is_not_said_before_a_try_has_failed()
    {
        await ArrangeAsync(dataDaysAgo: 30, digest: true);
        Copy("2026-12-10");
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();

        Assert.Empty(await LinesAsync(client));
    }

    // Without a digest too: a new installation is where nobody would see it otherwise.
    [Theory]
    [InlineData("feed", 3, null)]
    [InlineData("feed", 4, "Tokama hasn’t made a nightly copy of your data yet. What you can do")]
    [InlineData("save", 4, "Tokama hasn’t made a nightly copy of your data yet. What you can do")]
    [InlineData("nothing", 4, null)]
    public async Task Without_a_copy_the_oldest_feed_or_save_has_three_days(string data, int daysAgo, string? line)
    {
        await ArrangeAsync(dataDaysAgo: null, digest: false);
        await AddAsync(data, DigestPageSeed.Now.AddDays(-daysAgo));
        await using var factory = Factory(_ => throw new IOException());
        using var client = factory.CreateSignedInClient();

        await FailNightAsync(factory);

        Assert.Equal(line is null ? [] : [line], await LinesAsync(client));
    }

    [Theory]
    [InlineData("full", "2026-12-10", "No nightly copy of your data since 10 December: the disk is full. Free some space.", false)]
    [InlineData("full", null, "Tokama hasn’t made a nightly copy of your data yet: the disk is full. Free some space.", false)]
    [InlineData("read-only", "2026-12-10", "No nightly copy of your data since 10 December: Tokama can’t write to its backups folder. What you can do", true)]
    [InlineData("read-only", null, "Tokama hasn’t made a nightly copy of your data yet: it can’t write to its backups folder. What you can do", true)]
    public async Task The_line_names_why_the_last_try_failed(string fault, string? newest, string line, bool linked)
    {
        await ArrangeAsync(dataDaysAgo: 30, digest: true);
        Directory.CreateDirectory(Backups);
        if (newest is not null)
        {
            Copy(newest);
        }

        await using var factory = Factory(_ => fault == "full" ? 0 : long.MaxValue);
        using var client = factory.CreateSignedInClient();
        if (fault == "read-only")
        {
            File.SetUnixFileMode(Backups, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        }

        await FailNightAsync(factory);

        Assert.Equal([line], await LinesAsync(client));
        Assert.Equal(linked, (await client.GetStringAsync("/today", Ct)).Contains($"href=\"{_help}\"", StringComparison.Ordinal));
    }

    // No day to count from, so no waiting either; and it must not claim that there is no copy.
    [Fact]
    public async Task A_folder_that_cannot_be_read_is_said_at_once()
    {
        await ArrangeAsync(dataDaysAgo: null, digest: false);
        Copy("2026-12-21");
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        File.SetUnixFileMode(Backups, UnixFileMode.None);

        Assert.Equal(
            ["Tokama can’t open its backups folder, so it can’t tell whether your data has a nightly copy. What you can do"],
            await LinesAsync(client));
    }

    [Fact]
    public async Task The_line_goes_when_a_copy_works_again()
    {
        await ArrangeAsync(dataDaysAgo: 30, digest: true);
        Copy("2026-12-10");
        var full = true;
        await using var factory = Factory(_ => full ? 0 : long.MaxValue);
        using var client = factory.CreateSignedInClient();
        await FailNightAsync(factory);
        Assert.Single(await LinesAsync(client));

        full = false;
        await FailNightAsync(factory, fails: false);

        Assert.Empty(await LinesAsync(client));
    }

    [Fact]
    public async Task It_comes_before_the_line_about_email()
    {
        await ArrangeAsync(dataDaysAgo: 30, digest: true);
        await using (var context = db.NewContext())
        {
            context.Add(new MailAccount { Host = "smtp.example.com", LastFailedAt = DigestPageSeed.Now });
            await context.SaveChangesAsync(Ct);
        }

        await using var factory = Factory(_ => throw new IOException());
        using var client = factory.CreateSignedInClient();
        await FailNightAsync(factory);

        var lines = await LinesAsync(client);

        Assert.Equal(2, lines.Length);
        Assert.StartsWith("Tokama hasn’t made a nightly copy", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("Tokama couldn’t send your last email.", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_visitor_who_is_not_signed_in_is_told_nothing()
    {
        await ArrangeAsync(dataDaysAgo: 30, digest: true);
        await using var factory = Factory(_ => throw new IOException());
        await FailNightAsync(factory);
        using var client = factory.CreateClient();

        using var answer = await client.GetAsync("/today", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, answer.StatusCode);
        Assert.DoesNotContain("nightly copy", await answer.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_feature_off_there_is_no_line()
    {
        await ArrangeAsync(dataDaysAgo: 30, digest: true);
        Copy("2026-12-21");
        File.SetUnixFileMode(Backups, UnixFileMode.None); // said at once while the feature is on
        await using var factory = new TokamaWebFactory(db.ConnectionString, new Dictionary<string, string?> { ["Pruning:Enabled"] = "false" });
        using var client = factory.CreateSignedInClient();

        Assert.Empty(await LinesAsync(client));
    }

    // The line's link ends in this heading.
    [Fact]
    public void The_guide_has_the_part_that_the_line_links_to()
    {
        var guide = File.ReadAllLines(Path.Combine(ArchitectureTests.FindRepositoryRoot(), "docs", "backup.md"));

        Assert.Contains("## When the nightly copy fails", guide);
    }

    private static async Task FailNightAsync(TokamaWebFactory factory, bool fails = true)
    {
        var night = factory.Services.GetRequiredService<PruneRunner>().RunIfDueAsync(Ct);
        if (fails)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => night);
        }
        else
        {
            await night;
        }
    }

    private TokamaWebFactory Factory(Func<string, long> freeSpace, DateTimeOffset? now = null) => new(
        db.ConnectionString, clockStart: now,
        testServices: services => services.AddSingleton(new DatabaseCopies(TestDataFolder.For(db.ConnectionString), freeSpace)));

    /// <param name="dataDaysAgo">How old the followed feed is; null follows none.</param>
    private async Task ArrangeAsync(int? dataDaysAgo, bool digest)
    {
        await DigestPageSeed.ResetAsync(db);
        await db.EmptyAsync("mail_account", "saves");
        await using (var context = db.NewContext())
        {
            await TestAccount.SetAsync(context);
        }

        var reader = await DigestPageSeed.CreateAsync(db);
        if (digest)
        {
            await reader.ReadyAsync();
            await reader.DigestAsync();
        }

        if (dataDaysAgo is { } days)
        {
            await using var context = db.NewContext();
            if (!digest)
            {
                await reader.FeedAsync();
            }

            await context.Subscriptions.ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, DigestPageSeed.Now.AddDays(-days)), Ct);
        }
    }

    private async Task AddAsync(string data, DateTimeOffset at)
    {
        await using var context = db.NewContext();
        if (data == "feed")
        {
            var reader = await DigestPageSeed.CreateAsync(db, schedule: false);
            await reader.FeedAsync();
            await context.Subscriptions.ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAt, at), Ct);
        }
        else if (data == "save")
        {
            context.Add(new Save { Url = "https://example.com/a", CanonicalUrl = "https://example.com/a", SavedAt = at });
            await context.SaveChangesAsync(Ct);
        }
    }

    private void Copy(string day)
    {
        Directory.CreateDirectory(Backups);
        File.WriteAllBytes(Path.Combine(Backups, $"tokama-{day}.db"), [0]);
    }

    private static async Task<string[]> LinesAsync(HttpClient client)
    {
        var page = new HtmlParser().ParseDocument(await client.GetStringAsync("/today", Ct));
        return [.. page.QuerySelectorAll(".notice--warn").Select(notice => Spaces().Replace(notice.TextContent, " ").Trim())];
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
