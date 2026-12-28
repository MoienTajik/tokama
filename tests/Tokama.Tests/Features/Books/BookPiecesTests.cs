using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Tokama.Features.Books;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Books;

/// <summary>What the next book is written from, against real Postgres.</summary>
public sealed class BookPiecesTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateTimeOffset Now => BooksSeed.Now;

    // A third writer holds the row's key, so both presses find no row and both write it.
    [Fact]
    public async Task Two_take_outs_of_one_piece_at_once_leave_one_row()
    {
        var reader = await BooksSeed.CreateAsync(db);
        var saveId = await reader.SaveAsync("the save");

        var taken = await BothBehindAsync(
            holder => holder.BookExclusions.Add(new BookExclusion { Kind = BookPieceKind.Save, SourceId = saveId }),
            store => store.TakeOutAsync(BookPieceKind.Save, saveId, Ct));

        Assert.Equal([true, true], taken);
        Assert.Single(await reader.ExclusionsAsync());
    }

    [Fact]
    public async Task Two_presses_of_turn_on_at_once_make_one_row()
    {
        var reader = await BooksSeed.CreateAsync(db);

        await BothBehindAsync(
            holder => holder.BookSettings.Add(new BookSettings { DayOfWeek = 1, Minimum = 5 }),
            async store =>
            {
                await store.TurnOnAsync(Ct);
                return true;
            });

        var row = (await reader.SettingsAsync())!;
        Assert.Equal((true, BookStore.DefaultDay, BookStore.DefaultMinimum), (row.Enabled, row.DayOfWeek, row.Minimum));
    }

    /// <summary>Runs <paramref name="work"/> twice while a row that is not committed holds its key, then drops that row.</summary>
    private async Task<bool[]> BothBehindAsync(Action<TokamaDbContext> hold, Func<BookStore, Task<bool>> work)
    {
        await using var one = db.NewContext();
        await using var two = db.NewContext();
        Task<bool> Run(TokamaDbContext context) => work(new BookStore(context, new BookPieces(context), new FakeTimeProvider(Now)));

        Task<bool>[] both;
        await using (var holder = db.NewContext())
        await using (var held = await holder.Database.BeginTransactionAsync(Ct))
        {
            hold(holder);
            await holder.SaveChangesAsync(Ct);
            both = [Run(one), Run(two)];
            await using var watch = db.NewContext();
            var started = TimeProvider.System.GetTimestamp();
            while (await watch.Database
                       .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'")
                       .SingleAsync(Ct) < 2)
            {
                Assert.True(TimeProvider.System.GetElapsedTime(started) < TimeSpan.FromSeconds(30), "The two never waited.");
                await Task.Delay(20, Ct);
            }

            await held.RollbackAsync(Ct);
        }

        return await Task.WhenAll(both);
    }

    [Fact]
    public async Task A_piece_is_a_save_with_text_or_a_pick_marked_worth_it_for_28_days_that_no_book_has()
    {
        var reader = await BooksSeed.CreateAsync(db);
        var edge = Now - TimeSpan.FromDays(28);

        await reader.SaveAsync("save", Now.AddDays(-2), "https://site.example/save");
        await reader.SaveAsync("video", Now.AddDays(-3), kind: SaveKind.Video);
        await reader.SaveAsync("archived", Now.AddDays(-4), archived: true);
        await reader.SaveAsync("save on the last day", edge);
        await reader.SaveAsync("save one second too old", edge.AddSeconds(-1));
        await reader.SaveAsync("save without text", text: false);
        await reader.UsedAsync(BookPieceKind.Save, await reader.SaveAsync("save in a book"));
        await reader.ExcludeAsync(BookPieceKind.Save, await reader.SaveAsync("save taken out"));

        await reader.PickAsync("pick", Now.AddDays(-1));
        await reader.PickAsync("pick on the last day", edge);
        await reader.PickAsync("pick one second too old", edge.AddSeconds(-1));
        await reader.PickAsync("pick not interested", rating: PickRating.NotInterested);
        await reader.PickAsync("pick not rated", rating: null);
        await reader.PickAsync("pick without an item", item: false);
        await reader.UsedAsync(BookPieceKind.Pick, await reader.PickAsync("pick in a book"));
        await reader.ExcludeAsync(BookPieceKind.Pick, await reader.PickAsync("pick taken out"));

        var pieces = await ListAsync(reader);

        Assert.Equal(
            ["save on the last day", "pick on the last day", "archived", "video", "save", "pick"],
            pieces.Select(p => p.Title));
        var save = Assert.Single(pieces, p => p.Title == "save");
        Assert.Equal((BookPieceKind.Save, "site.example", false, 7, 14, true),
            (save.Kind, save.Site, save.IsVideo, save.Minutes, save.Characters, save.IsPointer));
        Assert.True(Assert.Single(pieces, p => p.Title == "video").IsVideo);
        var pick = Assert.Single(pieces, p => p.Title == "pick");
        Assert.Equal((BookPieceKind.Pick, "The Warm House", 1, 4, Now.AddDays(27)),
            (pick.Kind, pick.Site, pick.Minutes, pick.Characters, pick.LeavesAt));
    }

    [Fact]
    public async Task The_same_address_counts_once_and_stays_out_after_the_save_was_taken_out_and_deleted()
    {
        const string url = "https://site.example/twice";
        var reader = await BooksSeed.CreateAsync(db);
        var saveId = await reader.SaveAsync("the save", url: url);
        var pickId = await reader.PickAsync("the pick", url: url);
        Assert.Equal(["the save"], (await ListAsync(reader)).Select(p => p.Title));

        await using (var context = db.NewContext())
        {
            var store = new BookStore(context, new BookPieces(context), new FakeTimeProvider(Now));
            Assert.True(await store.TakeOutAsync(BookPieceKind.Save, saveId, Ct));
        }

        Assert.Empty(await ListAsync(reader));
        Assert.Equal(
            new[] { (BookPieceKind.Pick, pickId), (BookPieceKind.Save, saveId) }.OrderBy(x => x.Item2),
            (await reader.ExclusionsAsync()).Select(x => (x.Kind, x.SourceId)));

        await reader.Reader.SqlAsync($"DELETE FROM saves WHERE id = {saveId}");
        Assert.Empty(await ListAsync(reader));
    }

    [Fact]
    public async Task A_save_taken_out_leaves_the_pick_of_another_saved_address()
    {
        var reader = await BooksSeed.CreateAsync(db);
        var saveId = await reader.SaveAsync("the save", url: "https://site.example/this");
        var pickId = await reader.PickAsync("its pick", url: "https://site.example/this");
        await reader.SaveAsync("another save", url: "https://site.example/that");
        await reader.PickAsync("another pick", url: "https://site.example/that");

        await using (var context = db.NewContext())
        {
            var store = new BookStore(context, new BookPieces(context), new FakeTimeProvider(Now));
            Assert.True(await store.TakeOutAsync(BookPieceKind.Save, saveId, Ct));
        }

        Assert.Equal(
            new[] { (BookPieceKind.Pick, pickId), (BookPieceKind.Save, saveId) }.OrderBy(x => x.Item2),
            (await reader.ExclusionsAsync()).Select(x => (x.Kind, x.SourceId)));
    }

    [Fact]
    public async Task A_save_whose_text_is_gone_leaves_the_pick_of_its_address_and_two_picks_count_once()
    {
        var reader = await BooksSeed.CreateAsync(db);
        await reader.SaveAsync("save without text", url: "https://site.example/b", text: false);
        await reader.PickAsync("its pick", url: "https://site.example/b");
        await reader.PickAsync("marked second", Now.AddDays(-1), "https://site.example/c");

        // A second item with the same address, as a second feed gives it.
        await reader.PickAsync("marked first", Now.AddDays(-2), "https://site.example/c");

        Assert.Equal(["marked first", "its pick"], (await ListAsync(reader)).Select(p => p.Title));
    }

    [Fact]
    public async Task A_pick_taken_out_takes_the_readers_other_picks_of_its_address_with_it()
    {
        const string url = "https://site.example/marked-twice";
        var reader = await BooksSeed.CreateAsync(db);
        var first = await reader.PickAsync("marked first", Now.AddDays(-2), url);
        var second = await reader.PickAsync("marked second", Now.AddDays(-1), url);
        await reader.PickAsync("another address", url: "https://site.example/other");

        await using (var context = db.NewContext())
        {
            var store = new BookStore(context, new BookPieces(context), new FakeTimeProvider(Now));
            Assert.True(await store.TakeOutAsync(BookPieceKind.Pick, first, Ct));
        }

        Assert.Equal(["another address"], (await ListAsync(reader)).Select(p => p.Title));
        Assert.Equal([first, second], (await reader.ExclusionsAsync()).Select(x => x.SourceId));
    }

    [Fact]
    public async Task A_used_or_taken_out_address_stays_out_when_it_is_picked_again_or_saved_later()
    {
        const string used = "https://site.example/used";
        const string takenOut = "https://site.example/taken-out";
        var reader = await BooksSeed.CreateAsync(db);
        await reader.UsedAsync(BookPieceKind.Pick, await reader.PickAsync("used", Now.AddDays(-3), used));
        await reader.ExcludeAsync(BookPieceKind.Pick, await reader.PickAsync("taken out", Now.AddDays(-3), takenOut));

        await reader.PickAsync("used, picked again", url: used);
        await reader.PickAsync("taken out, picked again", url: takenOut);
        Assert.Empty(await ListAsync(reader));

        await reader.SaveAsync("saved later", url: used);
        await reader.SaveAsync("saved later too", url: takenOut);
        Assert.Empty(await ListAsync(reader));
    }

    [Fact]
    public async Task The_address_of_a_used_save_stays_out_after_its_text_is_gone()
    {
        const string url = "https://site.example/used-save";
        var reader = await BooksSeed.CreateAsync(db);
        await reader.UsedAsync(BookPieceKind.Save, await reader.SaveAsync("used save", Now.AddDays(-31), url, text: false));
        await reader.PickAsync("its address, picked later", url: url);

        Assert.Empty(await ListAsync(reader));
    }

    [Fact]
    public async Task Take_out_writes_all_its_rows_or_none()
    {
        const string url = "https://site.example/half";
        var reader = await BooksSeed.CreateAsync(db);
        var saveId = await reader.SaveAsync("the save", url: url);
        await reader.PickAsync("the pick", url: url);

        // The second insert, the one for the pick, fails.
        await using var context = db.NewContext();
        var refuse = FormattableString.Invariant(
            $"""
            CREATE FUNCTION refuse_exclusion() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''no''; END';
            CREATE TRIGGER refuse BEFORE INSERT ON book_exclusions FOR EACH ROW
                WHEN (NEW.kind = 'pick') EXECUTE FUNCTION refuse_exclusion()
            """);
        await context.Database.ExecuteSqlRawAsync(refuse, Ct);
        var store = new BookStore(context, new BookPieces(context), new FakeTimeProvider(Now));

        await Assert.ThrowsAsync<PostgresException>(() => store.TakeOutAsync(BookPieceKind.Save, saveId, Ct));

        Assert.Empty(await reader.ExclusionsAsync());
    }

    private async Task<List<BookPiece>> ListAsync(BooksSeed reader)
    {
        await using var context = db.NewContext();
        return await new BookPieces(context).ListAsync(Now, Ct);
    }
}
