using System.Text.RegularExpressions;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.DigestPage;

/// <summary>
/// The keys of a digest's snapshot become element ids and address hashes, so only plain ones may become tabs, and
/// never one of the page's own.
/// </summary>
internal static partial class TabKeys
{
    public const string All = "all";
    public const string Earlier = "earlier";
    public const string Read = "read";
    public const string NotPicked = "not-picked";

    private static readonly string[] _reserved = [All, Earlier, Read, NotPicked, "saved"];

    public static IReadOnlyList<DigestTab> Usable(IEnumerable<DigestTab> tabs) =>
        [.. tabs.Where(t => KeyRegex().IsMatch(t.Key) && !_reserved.Contains(t.Key)).DistinctBy(t => t.Key)];

    [GeneratedRegex(@"^[\p{L}\p{N}][\p{L}\p{N}-]{0,31}\z")]
    private static partial Regex KeyRegex();
}
