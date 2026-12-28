using System.Net;
using Tokama.Features.Tags;
using Tokama.Shared.Feeds;
using Tokama.Shared.SafeHttp;

namespace Tokama.Tests.Features.Tags;

/// <summary>
/// Does every new feed of the starter file answer? A stranger writes the file, so only addresses its rules accept are
/// fetched, with a time and a size limit. A line holds one word and the address as it is fetched, and after the list a
/// fixed sentence says what each word asks for. Nothing a server sent is written.
/// </summary>
internal static class StarterFeedCheck
{
    public const int MaxNew = 30;

    private const string _noAnswer = "no-answer";

    /// <summary>What a contributor does about a word, in the order the sentences are written.</summary>
    private static readonly (string Word, string Advice)[] _advice =
    [
        ("moved", "the feed has a new permanent address. Open it in a browser and put the new address in the file."),
        ("not-a-feed", "the address answers, but not with RSS or Atom. Look for the feed link on the site."),
        ("refused", "it redirects to an address the file may not name, for example one with http://."),
        ("too-large", "the feed is over 5 MB, so leave it out."),
        (_noAnswer, "it did not answer. Run the check again later, or say so in the pull request."),
        ("error", "the address gives an error, for example 404 or 410. Find the feed's current address, or leave it out."),
    ];

    public static SafeRequestOptions Request { get; } = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
        MaxBodyBytes = 5 * 1024 * 1024,
        // A redirect is an address too, and has to keep the rules of the file.
        Follow = next => TagRules.Canonical(next.AbsoluteUri) is not null,
    };

    /// <param name="older">The file as it was: only addresses it does not name are checked. Null checks all.</param>
    /// <returns>
    /// True when every address checked is <c>ok</c> or <c>moved</c>. A check of all feeds also passes with
    /// <c>no-answer</c>: a feed that is down for a moment is not a fault of the file.
    /// </returns>
    public static async Task<bool> RunAsync(
        ReadOnlyMemory<byte> file, ReadOnlyMemory<byte>? older, Func<Uri, CancellationToken, Task<SafeResponse>> fetch,
        TimeSpan retryAfter, Action<string> write, CancellationToken ct)
    {
        IReadOnlyList<TagEntry> tags;
        HashSet<string> known = new(StringComparer.Ordinal);
        try
        {
            tags = TagFile.Read(file.Span);
            if (older is { } before)
            {
                known.UnionWith(TagFile.Read(before.Span).SelectMany(t => t.Feeds).Select(f => TagRules.Canonical(f) ?? f));
            }
        }
        catch (InvalidOperationException e)
        {
            write(Line("unreadable:", e.Message));
            return false;
        }

        var problems = TagRules.Check(tags);
        if (problems.Count > 0)
        {
            foreach (var problem in problems)
            {
                write(Line("rule:", problem));
            }

            return false;
        }

        var added = tags.SelectMany(t => t.Feeds)
            .Select(address => (Address: address, Url: TagRules.Canonical(address)!))
            .Where(f => !known.Contains(f.Url))
            .ToList();
        if (older is not null && added.Count > MaxNew)
        {
            write($"Please split this pull request: it adds {added.Count} feeds, at most {MaxNew} are checked.");
            return false;
        }

        var words = new string[added.Count];
        await Parallel.ForAsync(0, added.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
            async (i, token) => words[i] = await WordAsync(new Uri(added[i].Url), fetch, retryAfter, token));
        for (var i = 0; i < added.Count; i++)
        {
            // The fetched form: a letter of another alphabet in a host name shows as xn--.
            write(Line(words[i], added[i].Url));
        }

        write($"{added.Count} feeds checked.");

        foreach (var (word, advice) in _advice.Where(a => words.Contains(a.Word)))
        {
            write($"{word}: {advice}");
        }

        return words.All(w => w is "ok" or "moved" || (w == _noAnswer && older is null));
    }

    // The word comes first and control characters go, so that no line of a stranger's can be a workflow command.
    private static string Line(string word, string text) =>
        $"{word} {string.Concat(text.Select(c => char.IsControl(c) ? ' ' : c))}".Replace("##[", "## [", StringComparison.Ordinal);

    private static async Task<string> WordAsync(
        Uri url, Func<Uri, CancellationToken, Task<SafeResponse>> fetch, TimeSpan retryAfter, CancellationToken ct)
    {
        try
        {
            var response = await fetch(url, ct);
            if (response.Error is SafeHttpError.Timeout or SafeHttpError.Network
                || response.StatusCode is HttpStatusCode.TooManyRequests or >= HttpStatusCode.InternalServerError)
            {
                await Task.Delay(retryAfter, ct);
                response = await fetch(url, ct);
            }

            return response.Error switch
            {
                SafeHttpError.Timeout or SafeHttpError.Network => _noAnswer,
                SafeHttpError.TooLarge => "too-large",
                SafeHttpError.Blocked or SafeHttpError.InvalidUrl => "refused",
                null when response.IsSuccess => FeedParser.Parse(response.Body, response.ContentType, response.FinalUrl) is null
                    ? "not-a-feed"
                    : response.PermanentUrl is null ? "ok" : "moved",
                null when response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                    or >= HttpStatusCode.InternalServerError => _noAnswer,
                _ => "error",
            };
        }
#pragma warning disable CA1031 // Whatever goes wrong with one address, its line says one word and no exception text.
        catch (Exception) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            return "error";
        }
    }
}
