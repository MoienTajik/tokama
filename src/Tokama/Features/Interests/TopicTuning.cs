using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Interests;

namespace Tokama.Features.Interests;

/// <summary>One topic the reader may want lower, and the list that each button would save.</summary>
/// <param name="OffTopic">The off-topic ratings of the window at the topic's weight, for the sentence on the card.</param>
/// <param name="BaseId">The version the texts were made from.</param>
/// <param name="Next">"med" or "low"; null for a topic that is low already.</param>
/// <param name="Lowered">The list with the topic at <paramref name="Next"/>.</param>
/// <param name="Removed">The list without the topic; null when a save would refuse that list.</param>
internal sealed record TuneOffer(string Topic, int OffTopic, long BaseId, string? Next, string? Lowered, string? Removed);

/// <summary>What the last answer did. <paramref name="Weight"/> is null when the topic was removed.</summary>
internal sealed record TunedTopic(string Topic, string? Weight);

/// <summary>
/// The offer to lower a topic after off-topic ratings. It only counts, and nothing changes without a press.
/// </summary>
internal static class TopicTuning
{
    public const int MinOffTopic = 3;

    /// <summary>A longer name gets no offer: Postgres could refuse it as a key of <c>interest_answers</c>.</summary>
    public const int MaxNameChars = 500;

    public static readonly TimeSpan Window = TimeSpan.FromDays(30);

    /// <summary>Two names are one topic when their keys are equal: the rule of the parser's "appears twice" check.</summary>
    public static string Key(string name) => name.ToUpperInvariant();

    /// <summary>
    /// The offers that hold now: most new off-topic ratings first, then the newest rating. Only ratings of picks that were
    /// made at the weight the topic has now count, so a topic that the reader lowered by hand starts again.
    /// </summary>
    public static async Task<IReadOnlyList<TuneOffer>> OffersAsync(
        TokamaDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var since = now - Window;
        var ratings = await (
            from state in db.PickStates.AsNoTracking()
            join pick in db.Picks on state.PickId equals pick.Id
            where pick.Weight != PickWeight.Exceptional && state.RatedAt > since
                && (state.Rating == PickRating.WorthIt
                    || (state.Rating == PickRating.NotInterested && state.Reason == RatingReason.OffTopic))
            select new { pick.Rule, pick.Weight, Off = state.Rating == PickRating.NotInterested, At = state.RatedAt!.Value })
            .ToListAsync(ct);
        // Most page views end here, after one query.
        if (ratings.Where(r => r.Off).GroupBy(r => (Key(r.Rule), r.Weight)).All(g => g.Count() < MinOffTopic)
            || await InterestVersions.LatestAsync(db, ct) is not [var current, ..]
            || !InterestsLayout.TryRead(current.Text, out var document))
        {
            return [];
        }

        var answers = await db.InterestAnswers.AsNoTracking()
            .ToDictionaryAsync(a => a.Topic, a => a.AnsweredAt, ct);
        var byTopic = ratings.ToLookup(r => Key(r.Rule));
        var found = new List<(TuneOffer Offer, int New, DateTimeOffset Newest)>();
        // A name that is there twice has no one row to change.
        foreach (var rows in document.Tabs.SelectMany(t => t.Topics).GroupBy(r => Key(r.Name)))
        {
            if (rows.Key.Length > MaxNameChars || rows.Count() != 1)
            {
                continue;
            }

            var row = rows.Single();
            var mine = byTopic[rows.Key].Where(r => WeightOf(r.Weight) == row.Weight).ToList();
            var fresh = mine.Where(r => !answers.TryGetValue(rows.Key, out var answered) || r.At > answered).ToList();
            if (fresh.Count >= MinOffTopic && fresh.TrueForAll(r => r.Off)
                && Offer(current.Id, document, row, mine.Count(r => r.Off)) is { } offer)
            {
                found.Add((offer, fresh.Count, fresh.Max(r => r.At)));
            }
        }

        return [.. found.OrderByDescending(f => f.New).ThenByDescending(f => f.Newest).Select(f => f.Offer)];
    }

    /// <summary>
    /// Remembers an answer. A press that changes the list writes it in the transaction of the new version
    /// (<see cref="InterestVersions.SaveAsync"/>).
    /// </summary>
    public static Task AnswerAsync(TokamaDbContext db, string topic, DateTimeOffset at, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO interest_answers (topic, answered_at) VALUES ({Key(topic)}, {at})
            ON CONFLICT (topic) DO UPDATE SET answered_at = excluded.answered_at
            """, ct);

    /// <summary>What the current version changed when an answer wrote it, else null.</summary>
    public static async Task<TunedTopic?> LastAsync(TokamaDbContext db, CancellationToken ct)
    {
        var versions = await db.Interests.AsNoTracking()
            .OrderByDescending(i => i.SavedAt).ThenByDescending(i => i.Id)
            .Take(2)
            .ToListAsync(ct);
        if (versions is not [var current, var before])
        {
            return null;
        }

        var keys = await db.InterestAnswers.AsNoTracking()
            .Where(a => a.AnsweredAt == current.SavedAt)
            .Select(a => a.Topic)
            .ToListAsync(ct);
        var now = InterestsParser.Parse(current.Text).Topics;
        // The weight decides, not only the time: "Keep it" on another topic can have the same time.
        return InterestsParser.Parse(before.Text).Topics
            .Where(t => keys.Contains(Key(t.Name)))
            .Select(t => new { t.Name, Old = t.Weight, New = now.FirstOrDefault(n => Key(n.Name) == Key(t.Name))?.Weight })
            .Where(t => t.New != t.Old)
            .Select(t => new TunedTopic(t.Name, t.New))
            .FirstOrDefault();
    }

    /// <summary>A pick's weight as the list writes it.</summary>
    private static string WeightOf(PickWeight weight) => weight switch
    {
        PickWeight.High => "high",
        PickWeight.Med => "med",
        PickWeight.Low => "low",
        _ => "",
    };

    private static TuneOffer? Offer(long baseId, InterestsDocument document, InterestsTopicRow row, int offTopic)
    {
        var next = row.Weight switch { "high" => "med", "med" => "low", _ => null };
        var lowered = next is null ? null : TextOf(document, row, row with { Weight = next });
        var removed = TextOf(document, row, null);
        return lowered is null && removed is null ? null : new TuneOffer(row.Name, offTopic, baseId, next, lowered, removed);
    }

    /// <summary>
    /// The list with one row changed, or without it and without a tab that it leaves empty. Null when a save would refuse
    /// the result, such as a list without topics.
    /// </summary>
    private static string? TextOf(InterestsDocument document, InterestsTopicRow row, InterestsTopicRow? to)
    {
        var tabs = new List<InterestsTab>();
        foreach (var tab in document.Tabs)
        {
            var at = tab.Topics.ToList().IndexOf(row);
            if (at < 0)
            {
                tabs.Add(tab);
            }
            else if (to is not null || tab.Topics.Count > 1)
            {
                tabs.Add(tab with { Topics = [.. tab.Topics.Take(at), .. to is null ? [] : new[] { to }, .. tab.Topics.Skip(at + 1)] });
            }
        }

        var text = InterestsLayout.Write(document with { Tabs = tabs });
        return InterestsInput.CheckStorable(text).Problems.Count == 0 && InterestsParser.Parse(text).Problems.Count == 0 ? text : null;
    }
}
