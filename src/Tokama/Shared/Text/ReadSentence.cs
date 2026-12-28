using static System.FormattableString;

namespace Tokama.Shared.Text;

/// <summary>What Tokama read for a digest, in the words /today and the ready email share.</summary>
public static class ReadSentence
{
    public static string Count(int n, string noun) => Invariant($"{n} {noun}{(n == 1 ? "" : "s")}");

    /// <param name="feeds">0 leaves the feeds out: the items they came from are pruned.</param>
    public static string Read(int inWindow, int considered, int dropped, int feeds)
    {
        var articles = dropped > 0
            ? Invariant($"{considered} of {Count(inWindow, "new article")}")
            : Count(considered, "new article");
        return feeds > 0 ? $"Tokama read {articles} from {Count(feeds, "feed")}" : $"Tokama read {articles}";
    }

    public static string Summary(int inWindow, int considered, int dropped, int feeds, int picks) =>
        Invariant($"{Read(inWindow, considered, dropped, feeds)} and picked {picks}.");
}
