using Tokama.Features.Interests.PickQuiz;

namespace Tokama.Tests.Features.Interests.PickQuiz;

/// <summary>Which articles "Check my picks" asks about.</summary>
public sealed class QuizChoiceTests
{
    private static Candidate Article(int id, bool picked) =>
        new(id, $"https://site.example/{id}", $"Article {id}", picked, DateTimeOffset.UnixEpoch);

    private static IEnumerable<Candidate> Picks(int count, bool read = false, int from = 1) =>
        Enumerable.Range(from, count).Select(i => Article(i, picked: true) with { Read = read });

    private static IEnumerable<Candidate> LeftOut(int count) =>
        Enumerable.Range(1001, count).Select(i => Article(i, picked: false));

    private static QuizChoice Choose(
        IEnumerable<Candidate> candidates, KnownArticles? previous = null, KnownArticles? missed = null,
        KnownArticles? everPicked = null) =>
        QuizChoice.From([.. candidates], previous ?? new(), missed ?? new(), everPicked ?? new(), new Random(7));

    [Theory]
    // picks, left out, then the picked and left-out articles of the quiz (0 and 0: no quiz)
    [InlineData(30, 40, 10, 10)]
    [InlineData(10, 10, 10, 10)]
    [InlineData(9, 30, 9, 11)]
    [InlineData(5, 15, 5, 15)]
    [InlineData(4, 30, 0, 0)]
    [InlineData(5, 14, 0, 0)]
    [InlineData(10, 9, 0, 0)]
    [InlineData(30, 9, 0, 0)]
    public void Twenty_articles_or_none(int picks, int leftOut, int picked, int others)
    {
        var choice = Choose(Picks(picks).Concat(LeftOut(leftOut)));

        Assert.Equal((picked, others), (choice.Articles.Count(a => a.Picked), choice.Articles.Count(a => !a.Picked)));
        Assert.Equal(picked + others, choice.Articles.Select(a => a.ItemId).Distinct().Count());
        Assert.Equal(picks, choice.Picks.Count);
    }

    [Fact]
    public void Unread_picks_come_first_and_read_ones_fill_up()
    {
        var choice = Choose(Picks(20, read: true).Concat(Picks(4, from: 100)).Concat(LeftOut(20)));

        Assert.Equal(10, choice.Articles.Count(a => a.Picked));
        Assert.Equal(4, choice.Articles.Count(a => a.Picked && !a.Read));
    }

    [Fact]
    public void Half_of_the_left_out_have_the_highest_scores_and_half_do_not_go_by_score()
    {
        var leftOut = LeftOut(100).Select((a, i) => a with { Score = i < 5 ? (short)4 : (short)1 });

        var choice = Choose(Picks(10).Concat(leftOut));

        var chosen = choice.Articles.Where(a => !a.Picked).ToList();
        Assert.Equal(5, chosen.Count(a => a.Score == 4));
        Assert.Equal(5, chosen.Count(a => a.Score == 1));
    }

    [Fact]
    public void The_two_kinds_are_mixed()
    {
        var kinds = Choose(Picks(10).Concat(LeftOut(10))).Articles.Select(a => a.Picked).ToList();

        Assert.NotEqual(kinds.OrderBy(picked => picked), kinds);
        Assert.NotEqual(kinds.OrderByDescending(picked => picked), kinds);
    }

    public static TheoryData<string, bool> Barred => new()
    {
        { "rated", true },
        { "rated", false },
        { "missed", false },
        { "a copy of a missed one, by address", false },
        { "a copy of a missed one, by title", true },
        { "too short", false },
        { "in the last quiz, by item", true },
        { "in the last quiz, by address", false },
        { "in the last quiz, by title", true },
        { "picked before, by address", false },
        { "no title", true },
    };

    [Theory]
    [MemberData(nameof(Barred))]
    public void An_article_with_a_reason_against_it_is_not_asked_about(string reason, bool picked)
    {
        var spoiled = Article(5000, picked);
        var previous = new KnownArticles();
        var missed = new KnownArticles();
        var everPicked = new KnownArticles();
        switch (reason)
        {
            case "rated":
                spoiled = spoiled with { Rated = true };
                break;
            case "missed":
                missed.Items.Add(spoiled.ItemId);
                break;
            case "a copy of a missed one, by address":
                missed.Addresses.Add(spoiled.Address!);
                break;
            case "a copy of a missed one, by title":
                missed.Titles.Add(spoiled.Title.ToUpperInvariant());
                break;
            case "too short":
                spoiled = spoiled with { TooShort = true };
                break;
            case "in the last quiz, by item":
                previous.Items.Add(spoiled.ItemId);
                break;
            case "in the last quiz, by address":
                previous.Addresses.Add(spoiled.Address!);
                break;
            case "in the last quiz, by title":
                previous.Titles.Add(spoiled.Title.ToUpperInvariant());
                break;
            case "picked before, by address":
                everPicked.Addresses.Add(spoiled.Address!);
                break;
            default:
                spoiled = spoiled with { Title = "" };
                break;
        }

        // Exactly enough without it, so that it would have to be taken if it counted.
        var choice = Choose(
            Picks(picked ? 4 : 5).Concat(LeftOut(picked ? 16 : 14)).Append(spoiled), previous, missed, everPicked);

        Assert.False(choice.Possible);
        Assert.DoesNotContain(choice.Picks, c => c.ItemId == spoiled.ItemId);
    }

    [Fact]
    public void A_short_article_that_was_picked_is_asked_about()
    {
        var choice = Choose(Picks(4).Append(Article(5000, picked: true) with { TooShort = true }).Concat(LeftOut(15)));

        Assert.Contains(choice.Articles, a => a.ItemId == 5000);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_same_address_or_title_comes_once(bool sameAddress, bool sameTitle)
    {
        var first = Article(5000, picked: true);
        var copy = Article(5001, picked: false) with
        {
            Address = sameAddress ? first.Address : "https://other.example/copy",
            Title = sameTitle ? first.Title.ToUpperInvariant() : "Another title",
        };

        var choice = Choose(Picks(4).Append(first).Concat(LeftOut(14)).Append(copy));

        Assert.False(choice.Possible);
        Assert.Equal(14, choice.LeftOut);
    }
}
