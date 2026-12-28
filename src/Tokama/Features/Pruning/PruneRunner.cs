using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Shared.Data;

namespace Tokama.Features.Pruning;

/// <summary>
/// One pass over <c>feeds</c>, <c>items</c> and <c>save_texts</c>. "Followed" means a row in <c>subscriptions</c>.
/// Every time is a parameter from <see cref="TimeProvider"/>.
/// <para>
/// Each step and each batch is its own short transaction, so no other writer waits long.
/// </para>
/// </summary>
internal sealed class PruneRunner(
    IDbContextFactory<TokamaDbContext> contexts, DatabaseCopies copies, TimeProvider time, IOptions<PruningOptions> options,
    ILogger<PruneRunner> logger)
{
    /// <summary>
    /// A fetch stores at most 200 entries of a feed. Twice that leaves room for 200 rows the feed no longer lists (renamed
    /// or removed posts), which would otherwise push a listed post out. A deleted listed post comes back as a new item at
    /// the next fetch. A test ties the number to the one a fetch stores.
    /// </summary>
    internal const int KeepNewestPerFeed = 400;

    private const int _itemBatch = 1000;

    private const int _freePagesKept = 1000; // 4 MB

    // How long a feed that no digest used stays marked before it goes. Longer than a digest run or an Undo, and than the
    // time between two restarts, each of which runs one more pass; shorter than a day, so the next nightly pass takes it.
    private static readonly TimeSpan _unusedFor = TimeSpan.FromHours(12);

    private DateOnly? _doneDay;

    /// <summary>
    /// Runs the day's work when it is due, until the copy and one pass end without an error. The day is that of the last
    /// <see cref="PruningOptions.RunAtUtc"/> that has passed, so a machine that is off at that time does the work when it is
    /// next on. The day is kept in memory, so a restart costs one more pass, which is harmless, and no second copy: the file
    /// is what says that there is one.
    /// </summary>
    public async Task RunIfDueAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime - options.Value.RunAtUtc.ToTimeSpan());
        if (_doneDay == today)
        {
            return;
        }

        // The copy comes first: what the pass deletes is gone for good.
        var copied = await CopyAsync(today, ct);

        // On a full disk the pass is what helps. After any other failure the file may be damaged, and deleting rows and
        // moving pages would make that worse, every few minutes.
        if (copied || copies.LastTryFoundTheDiskFull)
        {
            await RunOnceAsync(ct);
            await CompactAsync(ct);
        }

        if (!copied)
        {
            // Said only now, after the pass. The worker tries again soon, and /health turns red while it keeps failing.
            // Fixed text and no inner exception: the worker logs all of it.
            throw new InvalidOperationException("The nightly copy failed.");
        }

        _doneDay = today;
    }

    private async Task<bool> CopyAsync(DateOnly today, CancellationToken ct)
    {
        var started = time.GetTimestamp();
        try
        {
            // The calls block their thread. A stop does not wait for them: what they leave, the next start removes.
            if (await Task.Run(() => copies.WriteNightly(today), ct).WaitAsync(ct) is { } copy)
            {
                var durationMs = (long)time.GetElapsedTime(started).TotalMilliseconds;
                PruningLog.Copied(logger, copy.Name, copy.Bytes / 1024 / 1024, durationMs);
                if (copy.OldCopiesStay is { } error)
                {
                    PruningLog.OldCopiesStay(logger, error);
                }
            }

            return true;
        }
#pragma warning disable CA1031 // Whatever stops the copy is logged, and the caller decides about the pass.
        catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
        {
            // Never SQLite's text or a path: the fixed message, or what kind of failure it was.
            PruningLog.CopyFailed(logger, e switch
            {
                DatabaseStartException => e.Message,
                SqliteException sqlite => string.Create(CultureInfo.InvariantCulture, $"SQLite code {sqlite.SqliteErrorCode}"),
                _ => e.GetType().Name,
            });
            return false;
        }
    }

    /// <summary>
    /// Gives the free pages back to the disk, a few at a time so that other writers get their turn, and lets SQLite
    /// bring its statistics up to date. Never a <c>VACUUM</c> of the live file.
    /// </summary>
    private async Task CompactAsync(CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        async Task<long> FreePagesAsync() =>
            (await db.Database.SqlQueryRaw<long>("SELECT freelist_count AS \"Value\" FROM pragma_freelist_count").ToListAsync(ct))[0];

        for (var free = await FreePagesAsync(); free > _freePagesKept;)
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA incremental_vacuum(1000)", ct);
            var left = await FreePagesAsync();
            if (left >= free)
            {
                break;
            }

            free = left;

            // Real time, not the app's clock: this is a turn for the other writers.
            await Task.Delay(TimeSpan.FromMilliseconds(50), ct);
        }

        await db.Database.ExecuteSqlRawAsync("PRAGMA optimize", ct);
    }

    public async Task<PruneResult> RunOnceAsync(CancellationToken ct)
    {
        var started = time.GetTimestamp();
        var now = time.GetDbNow();
        var itemCutoff = now.AddDays(-options.Value.ItemDays);
        var orphanCutoff = now.AddDays(-options.Value.OrphanFeedDays);
        var unusedCutoff = now - _unusedFor;
        var saveTextCutoff = now.AddDays(-options.Value.SaveTextDays);
        int saveTexts = 0, items = 0, orphaned = 0, returned = 0, feeds = 0;
        var completed = false;
        try
        {
            await using var db = await contexts.CreateDbContextAsync(ct);
            returned = await db.Feeds
                .Where(f => f.OrphanedAt != null && db.Subscriptions.Any(s => s.FeedId == f.Id))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.OrphanedAt, (DateTimeOffset?)null), ct);
            orphaned = await db.Feeds
                .Where(f => f.OrphanedAt == null && !db.Subscriptions.Any(s => s.FeedId == f.Id))
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.OrphanedAt, now), ct);
            saveTexts = await db.SaveTexts
                .Where(t => db.Saves.Any(s => s.Id == t.SaveId && s.SavedAt < saveTextCutoff))
                .ExecuteDeleteAsync(ct);

            var feedsWithOldItems = await db.Items.Where(i => i.FirstSeenAt < itemCutoff).Select(i => i.FeedId).Distinct().ToListAsync(ct);
            foreach (var feedId in feedsWithOldItems)
            {
                // "Id" ascends on purpose: the items of one fetch share first_seen_at and are inserted newest first, so
                // the lowest ids are the newest entries.
                var due = db.Items.Where(i => i.FeedId == feedId)
                    .OrderByDescending(i => i.FirstSeenAt).ThenBy(i => i.Id)
                    .Skip(KeepNewestPerFeed)
                    .Where(i => i.FirstSeenAt < itemCutoff)
                    .Select(i => i.Id)
                    .Take(_itemBatch);
                int deleted;
                do
                {
                    deleted = await db.Items.Where(i => due.Contains(i.Id)).ExecuteDeleteAsync(ct);
                    items += deleted;
                }
                while (deleted == _itemBatch);
            }

            // What may be deleted: nobody follows the feed, and it is either long unfollowed with no recent item, or no
            // digest ever used one of its items.
            var canGo = db.Feeds.Where(f => !db.Subscriptions.Any(s => s.FeedId == f.Id)
                && ((f.OrphanedAt < orphanCutoff && !db.Items.Any(i => i.FeedId == f.Id && i.FirstSeenAt >= itemCutoff))
                    || (f.OrphanedAt < unusedCutoff
                        && !db.Items.Any(i => i.FeedId == f.Id && db.DigestItems.Any(d => d.ItemId == i.Id)))));

            // One statement per feed, which checks again: a feed that no digest used can hold tens of thousands of items, and
            // nothing else can write while one goes.
            foreach (var id in await canGo.Select(f => f.Id).ToListAsync(ct))
            {
                feeds += await canGo.Where(f => f.Id == id).ExecuteDeleteAsync(ct);
            }

            completed = true;
        }
        finally
        {
            // Also when the pass fails: what it deleted before cannot be restored, so the counts must be in the log.
            var durationMs = (long)time.GetElapsedTime(started).TotalMilliseconds;
            PruningLog.Passed(logger, items, orphaned, returned, feeds, saveTexts, completed, durationMs);
        }

        return new PruneResult(items, returned, feeds);
    }
}
