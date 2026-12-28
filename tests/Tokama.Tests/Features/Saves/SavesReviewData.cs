using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>
/// Rows for the visual review of <c>/saved</c> and <c>/settings/extension</c> (see <see cref="ReviewHost"/>): the owner has
/// a bookmark, saves whose note is written (one of them a video), being written and failed, a link only, one archived
/// save and three connected browsers (both names, the system only, none). The times are relative to the review
/// host's fixed clock.
/// </summary>
internal static class SavesReviewData
{
    private static readonly DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    public static async Task InsertAsync(string connectionString)
    {
        await using var db = new TestContexts(connectionString).CreateDbContext();
        var ct = CancellationToken.None;

        var stamp = (await db.Accounts.Select(a => a.SessionStamp).SingleAsync(ct))!;
        db.ExtensionTokens.AddRange(
            new ExtensionToken { TokenHash = [1], SessionStamp = stamp, CreatedAt = _now.AddDays(-49), ConnectedAt = _now.AddDays(-49), LastUsedAt = _now.AddDays(-12) },
            new ExtensionToken { TokenHash = [2], SessionStamp = stamp, CreatedAt = _now.AddDays(-7), ConnectedAt = _now.AddDays(-7), LastUsedAt = _now.AddHours(-2), System = ExtensionSystem.Windows },
            new ExtensionToken { TokenHash = [3], SessionStamp = stamp, CreatedAt = _now.AddHours(-3), ConnectedAt = _now.AddHours(-3), LastUsedAt = _now.AddMinutes(-5), Browser = ExtensionBrowser.Edge, System = ExtensionSystem.MacOs });

        Add("Trail shoes after 800 km: what wore out first", "slowmiles.example", 7, _now.AddHours(-2));
        Add("What a year of heat-pump bills looks like in a 1930s house", "thewarmhouse.example", 9, _now.AddHours(-5));
        Add("Repairing a split seam on a canvas tent, start to finish", "video.example", 48, _now.AddDays(-1), kind: SaveKind.Video);
        Add("Lake loop: trail map", "maps.example", 1, _now.AddDays(-2), text: false);
        Add("Why your loft is colder than your fridge", "thewarmhouse.example", 6, _now.AddDays(-2).AddHours(-1));
        Add("How bees find their way home", "gardenyear.example", 5, _now.AddDays(-2).AddHours(-2));
        Add("A beginner’s guide to rye", "kitchenbench.example", 11, _now.AddDays(-3), archived: true);
        await db.SaveChangesAsync(ct);

        await NoteAsync("What a year", new()
        {
            Status = SaveNoteStatus.Ok,
            Verdict = SaveVerdict.Read,
            VerdictWhy = "The month-by-month bills and the cost of each fix are the value, and a summary can’t carry a table.",
            Summary = "A homeowner publishes twelve months of bills before and after replacing a gas boiler with a heat pump. Winter bills fell by a third, but only once the draughts were fixed.",
            Points = """[{"point":"The bills fell only after the house was draught-proofed.","quote":"our winter bills fell by a third, but only after we fixed the draughts"},{"point":"The installer’s price left out the insulation work.","quote":"the quote covered the pump and nothing about the walls"},{"point":"The pump was cheapest when it ran low and steady.","quote":"we stopped turning it off at night and the bills went down again"}]"""
        });
        await NoteAsync("Repairing", new()
        {
            Status = SaveNoteStatus.Ok,
            Verdict = SaveVerdict.Summary,
            VerdictWhy = "The steps are short. The rest is one long demonstration.",
            Summary = "A repairer closes a split seam on a canvas tent with a patch and two rows of stitching, then seals it.",
            Points = """[{"point":"Seal the stitches, not only the patch.","quote":"every needle hole is a leak until you seal it"}]"""
        });
        await NoteAsync("Trail shoes", new() { Status = SaveNoteStatus.Pending, DueAt = _now });
        await NoteAsync("Why your loft", new() { Status = SaveNoteStatus.Failed, ErrorKind = "key_invalid" });
        await NoteAsync("How bees", new() { Status = SaveNoteStatus.Failed, ErrorKind = "bad_model_answer", Retries = 3 });
        await db.SaveChangesAsync(ct);

        async Task NoteAsync(string titleStart, SaveDigestNote note)
        {
            note.SaveId = await db.Saves.Where(s => s.Title.StartsWith(titleStart)).Select(s => s.Id).SingleAsync(ct);
            db.SaveDigestNotes.Add(note);
        }

        void Add(string title, string host, short minutes, DateTimeOffset at, SaveKind kind = SaveKind.Page, bool text = true, bool archived = false)
        {
            var url = $"https://{host}/{Guid.NewGuid():N}";
            var save = new Save { Url = url, CanonicalUrl = url, Title = title, Kind = kind, ReadMinutes = minutes, SavedAt = at, ArchivedAt = archived ? at : null };
            db.Saves.Add(save);
            if (text)
            {
                db.SaveChanges();
                db.SaveTexts.Add(new SaveText { SaveId = save.Id, Text = "sample text" });
            }
        }
    }
}
