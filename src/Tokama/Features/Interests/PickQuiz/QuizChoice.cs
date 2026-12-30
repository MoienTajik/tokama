namespace Tokama.Features.Interests.PickQuiz;

/// <summary>An article of a finished digest of the last weeks, picked or left out.</summary>
/// <param name="Address">Its canonical address, when it has one.</param>
internal sealed record Candidate(long ItemId, string? Address, string Title, bool Picked, DateTimeOffset DigestStartedAt)
{
    public bool Rated { get; init; }

    public bool Read { get; init; }

    public bool TooShort { get; init; }

    public short? Score { get; init; }

    public string? Topic { get; init; }
}

/// <summary>Articles known by their item, their canonical address or their title.</summary>
internal sealed class KnownArticles
{
    public HashSet<long> Items { get; } = [];

    public HashSet<string> Addresses { get; } = new(StringComparer.Ordinal);

    public HashSet<string> Titles { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool Has(Candidate c) =>
        Items.Contains(c.ItemId) || (c.Address is not null && Addresses.Contains(c.Address)) || Titles.Contains(c.Title);
}

/// <summary>What a new quiz would hold.</summary>
/// <param name="Picks">Every picked article a quiz could ask about.</param>
/// <param name="LeftOut">How many left-out articles a quiz could ask about.</param>
/// <param name="Articles">The quiz in its order; empty when 20 can't be filled.</param>
internal sealed record QuizChoice(IReadOnlyList<Candidate> Picks, int LeftOut, IReadOnlyList<Candidate> Articles)
{
    public const int Size = 20;
    public const int MinPicks = 5;
    private const int _mostPicks = 10;

    public bool Possible => Articles.Count > 0;

    /// <summary>The left-out articles a quiz needs beside the picks there are.</summary>
    public int LeftOutNeeded => Size - Math.Min(Picks.Count, _mostPicks);

    public bool FewPicks => Picks.Count < MinPicks;

    /// <summary>Why there is no quiz, when <see cref="Possible"/> is false.</summary>
    public string WhyNot => FewPicks
        ? $"Check my picks needs at least {MinPicks} recent picks you haven’t rated, and {ThereAre(Picks.Count)}."
        : $"Check my picks needs {LeftOutNeeded} recent articles that Tokama left out, and {ThereAre(LeftOut)}.";

    private static string ThereAre(int count) =>
        count == 1 ? "there is 1" : count == 0 ? "there are none" : FormattableString.Invariant($"there are {count}");

    /// <param name="previous">The articles of the quiz before this one: none of them comes again.</param>
    /// <param name="missed">The articles marked "Should have picked": neither they nor their copies are asked about.</param>
    /// <param name="everPicked">What any digest picked or counted as covered: none of it is "left out".</param>
    public static QuizChoice From(
        IReadOnlyList<Candidate> candidates, KnownArticles previous, KnownArticles missed, KnownArticles everPicked,
        Random random)
    {
        var fresh = Shuffled(candidates, random)
            .Where(c => !c.Rated && c.Title.Length > 0 && !previous.Has(c) && !missed.Has(c))
            .ToList();
        var taken = new KnownArticles();
        bool Take(Candidate c)
        {
            if (taken.Has(c))
            {
                return false;
            }

            taken.Items.Add(c.ItemId);
            taken.Titles.Add(c.Title);
            if (c.Address is not null)
            {
                taken.Addresses.Add(c.Address);
            }

            return true;
        }

        // Unread first. The picks go first, so that no left-out copy of one gets in.
        var picks = fresh.Where(c => c.Picked).OrderBy(c => c.Read).Where(Take).ToList();
        var leftOut = fresh
            .Where(c => !c.Picked && !c.TooShort && !everPicked.Has(c))
            .Where(Take)
            .ToList();

        var choice = new QuizChoice(picks, leftOut.Count, []);
        if (choice.FewPicks || leftOut.Count < choice.LeftOutNeeded)
        {
            return choice;
        }

        // Half are those the model came closest to picking, the rest any others.
        var best = leftOut.OrderByDescending(c => c.Score ?? 0).Take((choice.LeftOutNeeded + 1) / 2).ToList();
        var others = leftOut.Except(best).Take(choice.LeftOutNeeded - best.Count);
        return choice with
        {
            Articles = Shuffled([.. picks.Take(Size - choice.LeftOutNeeded), .. best, .. others], random),
        };
    }

    private static Candidate[] Shuffled(IReadOnlyList<Candidate> candidates, Random random)
    {
        Candidate[] shuffled = [.. candidates];
        random.Shuffle(shuffled);
        return shuffled;
    }
}
