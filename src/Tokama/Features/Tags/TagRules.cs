using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tokama.Shared.Interests;
using Tokama.Shared.SafeHttp;
using Tokama.Shared.Text;

namespace Tokama.Features.Tags;

/// <summary>
/// The rules of the file of starter tags. Contributors write it, so it is checked like any text from outside.
/// </summary>
public static partial class TagRules
{
    private const int _tagsMax = 40;
    private const int _labelMax = 40;
    private const int _descriptionMax = 160;
    private const int _topicsMax = 1000;
    internal const int MaxFeedsPerTag = 15;

    /// <summary>
    /// A query parameter looks like a private address when its name, or a part of it between <c>_ - . [ ]</c>, is one of
    /// these. Whole words only: <c>keyword</c> and <c>design</c> are ordinary parameters.
    /// </summary>
    private static readonly HashSet<string> _secretNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "token", "accesstoken", "key", "apikey", "authkey", "passkey", "auth", "oauth", "secret", "sig", "signature",
        "pass", "passwd", "password",
    };

    [GeneratedRegex(@"^[a-z0-9-]{2,32}\z")]
    private static partial Regex KeyShape();

    /// <summary>The texts of a tag as Tokama checks and shows them.</summary>
    public static TagEntry Clean(TagEntry tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return tag with
        {
            Label = tag.Label.Trim(),
            Description = tag.Description.Trim(),
            Topics = tag.Topics.Replace("\r\n", "\n", StringComparison.Ordinal).Trim(),
        };
    }

    /// <summary>What is wrong with the tags of a file; nothing when they can be shipped.</summary>
    public static IReadOnlyList<string> Check(IReadOnlyList<TagEntry> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);

        var problems = new List<string>();
        if (tags.Count > _tagsMax)
        {
            problems.Add($"There are {tags.Count} tags. The file holds at most {_tagsMax}.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var topicNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in tags)
        {
            // The reader refuses a null property, but not a null in a list.
            if (entry is null)
            {
                problems.Add("The list of tags has an empty entry.");
                continue;
            }

            var tag = Clean(entry);
            var name = PlainText.Take(tag.Key, 32);
            void Problem(string text) => problems.Add($"{name}: {text}");

            if (!KeyShape().IsMatch(tag.Key))
            {
                Problem("The key must be 2 to 32 small letters, digits or hyphens.");
                continue;
            }

            if (!keys.Add(tag.Key))
            {
                Problem("This key is in the file twice.");
                continue;
            }

            foreach (var (field, text) in new[] { ("label", tag.Label), ("description", tag.Description), ("starter topics", tag.Topics) })
            {
                if (text.EnumerateRunes().FirstOrDefault(IsHidden) is { Value: > 0 } hidden)
                {
                    Problem($"The {field} must not hold the invisible or direction-changing character U+{hidden.Value:X4}.");
                }
            }

            if (!IsOneLine(tag.Label, _labelMax))
            {
                Problem($"The label must be one line of 1 to {_labelMax} characters.");
            }
            else if (!labels.Add(tag.Label))
            {
                Problem("Another tag has this label.");
            }

            if (!IsOneLine(tag.Description, _descriptionMax))
            {
                Problem($"The description must be one line of 1 to {_descriptionMax} characters.");
            }

            CheckTopics(tag.Label, tag.Topics, tag.Key, topicNames, Problem);

            if (tag.Feeds.Count is 0 or > MaxFeedsPerTag)
            {
                Problem($"A tag has 1 to {MaxFeedsPerTag} feeds, not {tag.Feeds.Count}.");
            }

            foreach (var address in tag.Feeds)
            {
                var (url, why) = Read(address);
                if (url is null)
                {
                    Problem($"Tokama can’t take this address, {why}: {PlainText.Take(address ?? "(empty)", 200)}");
                }
                else if (!addresses.TryAdd(url, tag.Key))
                {
                    Problem($"This feed is in the file twice, also in {addresses[url]}: {url}");
                }
            }
        }

        return problems;
    }

    /// <summary>
    /// The stored form of a feed address of the file, or null when the file must not name it: it has to be a public
    /// <c>https</c> address with a host name, on the usual port, with nothing in it that looks like a secret.
    /// </summary>
    public static string? Canonical(string? address) => Read(address).Url;

    /// <summary>The stored form of an address, or why the file must not name it.</summary>
    private static (string? Url, string? Why) Read(string? address)
    {
        // Asked of the address as written: a URL reader drops such a character from a host name and hides it in a path.
        if (address?.EnumerateRunes().FirstOrDefault(IsHidden) is { Value: > 0 } hidden)
        {
            return (null, $"it holds the invisible or direction-changing character U+{hidden.Value:X4}");
        }

        if (address is null || !address.StartsWith("https://", StringComparison.Ordinal))
        {
            return (null, "it must start with https://");
        }

        // Asked first: the next reader refuses such an address without saying why.
        if (Uri.TryCreate(address, UriKind.Absolute, out var named) && named.UserInfo.Length > 0)
        {
            return (null, "it must not name a user");
        }

        if (!WebAddress.TryParse(address, out var url))
        {
            return (null, "it is not a web address, or it is too long");
        }

        var why = url switch
        {
            { IsDefaultPort: false } => "it must use the usual port",
            _ when url.HostNameType != UriHostNameType.Dns => "it must name a host, not an IP address",
            _ when url.IdnHost.EndsWith('.') => "the host name must not end with a dot",
            _ when !SafeUrl.IsFetchable(url) => "the host is not a public one",
            _ when SecretName(url.Query) is { } name => $"the parameter “{PlainText.Take(name, 40)}” looks like a secret",
            _ => null,
        };
        return why is null ? (CanonicalUrl.ForFeed(url), null) : (null, why);
    }

    private static string? SecretName(string query) => query.TrimStart('?').Split('&')
        .Select(part => Uri.UnescapeDataString(part.Split('=')[0]))
        .FirstOrDefault(name => _secretNames.Contains(name) || name.Split('_', '-', '.', '[', ']').Any(_secretNames.Contains));

    /// <summary>
    /// A character a reviewer does not see, or that turns the text around: a hidden sentence in a topic would reach the
    /// model. Format characters (zero width, direction marks, "tag" characters), unassigned and private ones, the line
    /// and paragraph separators, variation selectors and the blank fillers.
    /// </summary>
    private static bool IsHidden(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
        || rune.Value is 0x034F or 0x115F or 0x1160 or 0x17B4 or 0x17B5 or 0x3164 or 0xFFA0
            or (>= 0x180B and <= 0x180F) or (>= 0xFE00 and <= 0xFE0F) or (>= 0xE0100 and <= 0xE01EF);

    private static bool IsOneLine(string text, int max) => text.Length > 0 && text.Length <= max && !text.Any(char.IsControl);

    // Each tag's topics are read alone, under its own heading: the parser allows 12 headings, the file more tags.
    private static void CheckTopics(
        string label, string topics, string key, Dictionary<string, string> topicNames, Action<string> problem)
    {
        if (topics.Length == 0)
        {
            return;
        }

        if (topics.Length > _topicsMax)
        {
            problem($"The starter topics must be at most {_topicsMax} characters.");
            return;
        }

        if (topics.Any(c => char.IsControl(c) && c is not ('\n' or '\t')))
        {
            problem("The starter topics hold a character that is not text.");
            return;
        }

        var parsed = InterestsParser.Parse($"### {label}\n{topics}");
        var lines = topics.Split('\n').Count(l => !string.IsNullOrWhiteSpace(l));
        foreach (var found in parsed.Problems)
        {
            problem(found.Message);
        }

        // One mistake, one line: the parser's own message wins over this general one.
        if (parsed.Problems.Count == 0
            && (parsed.Topics.Count != lines || parsed.Groups.Count != 1 || parsed.Groups[0].Label != label))
        {
            problem("Each line of the starter topics must be a topic, like “- [high] Topic: details”.");
        }

        foreach (var topic in parsed.Topics)
        {
            if (!topicNames.TryAdd(topic.Name, key) && topicNames[topic.Name] != key)
            {
                problem($"The tag {topicNames[topic.Name]} has a topic “{topic.Name}” too.");
            }
        }
    }
}
