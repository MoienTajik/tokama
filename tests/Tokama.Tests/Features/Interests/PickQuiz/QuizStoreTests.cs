using Microsoft.EntityFrameworkCore;
using Tokama.Features.Interests.PickQuiz;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Interests.PickQuiz;

/// <summary>What the database hands to the selection of "Check my picks".</summary>
public sealed class QuizStoreTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_the_articles_with_nothing_against_them_are_counted_and_asked_about()
    {
        await QuizSeed.InsertAsync(db, picked: 20, leftOut: 30, _now.AddDays(-2));
        await QuizSeed.InsertAsync(db, picked: 3, leftOut: 5, _now.AddDays(-31), kind: "old ");
        await using (var context = db.NewContext())
        {
            var items = await context.Items.ToDictionaryAsync(i => i.Title, Ct);
            var picks = await context.Picks.ToDictionaryAsync(p => p.Title, Ct);
            var read = Enumerable.Range(1, 10).Select(i => picks[$"Picked {i}"].Id);
            context.PickStates.AddRange(read.Select(id => new PickState { PickId = id, ReadAt = _now }));
            picks["Picked 11"].Weight = PickWeight.Exceptional;
            picks["Picked 11"].Rule = "exceptional";

            // Each of the six first left-out articles has one thing against it.
            picks["Picked 12"].AlsoCovered = [new AlsoCoveredLink("Another source", "Another title", items["Left 1"].Url!)];
            foreach (var title in (string[])["Left 2", "Left old 1"])
            {
                var sent = await context.DigestItems.SingleAsync(d => d.ItemId == items[title].Id, Ct);
                context.MissedPicks.Add(new MissedPick { DigestId = sent.DigestId, ItemId = sent.ItemId, CreatedAt = _now });
            }

            items["Left 3"].Title = items["Left 2"].Title;
            items["Left 4"].CanonicalUrl = items["Left 2"].CanonicalUrl;
            items["Left 5"].Title = items["Left old 1"].Title; // a copy of a miss from before the last 30 days
            items["Left 6"].Text = "Too short to be judged.";
            await context.SaveChangesAsync(Ct);
        }

        await using var store = db.NewContext();
        var first = await QuizStore.StateAsync(store, _now, Ct);
        Assert.Equal((20, 24), (first.Next!.Picks.Count, first.Next.LeftOut));

        await QuizStore.StartAsync(store, 0, _now, Ct);
        var started = await QuizStore.StateAsync(store, _now, Ct);
        var picked = started.Articles.Where(a => a.Picked).ToList();
        // Ten picks are unread and ten read: the unread ones are the ten of the quiz.
        Assert.Equal(
            Enumerable.Range(11, 10).Select(i => $"Picked {i}").Order(), picked.Select(a => a.Title).Order());
        Assert.Equal(
            ["Picked 11"], picked.Where(a => a.Topic is null).Select(a => a.Title));
        Assert.All(picked.Where(a => a.Title != "Picked 11"), a => Assert.Equal("canary-rule", a.Topic));

        foreach (var article in started.Articles)
        {
            await QuizStore.AnswerAsync(store, article.QuizId, article.Position, answer: true, Ct);
        }

        // The same day: what was just asked about does not count again.
        var second = await QuizStore.StateAsync(store, _now, Ct);
        Assert.Equal((10, 14), (second.Next!.Picks.Count, second.Next.LeftOut));
    }
}
