using System.Globalization;
using System.Text.RegularExpressions;
using Tokama.Shared.Interests;

namespace Tokama.Features.Interests;

/// <summary>What a save checks before anything is stored: the normalized text and the problems to show.</summary>
internal sealed record InterestsCheck(string Text, IReadOnlyList<string> Problems);

internal static partial class InterestsInput
{
    /// <summary>UTF-16 units, the same count as the textarea's <c>maxlength</c>.</summary>
    public const int MaxChars = 20_000;

    private const int _maxNotTopics = 5;

    [GeneratedRegex(@"^- \[[^\]\n]*\](?!\()", RegexOptions.CultureInvariant)]
    private static partial Regex LooksLikeTopic();

    private static readonly string[] _numberWords = ["", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine"];

    private const string _nulMessage =
        "Your list has a hidden character that can't be saved, usually from pasted text. Paste it again as plain text, then save.";

    /// <summary>
    /// The order is the rule: the length first, so the parser never sees text over the cap; then the NUL character,
    /// which text in the database must not hold; then the parser's problems. The first step that fails is the only one shown.
    /// </summary>
    public static InterestsCheck Check(string? posted)
    {
        var check = CheckStorable(posted);
        return check.Problems.Count > 0 ? check
            : check with { Problems = [.. InterestsParser.Parse(check.Text).Problems.Select(p => p.Message), .. NotTopics(check.Text)] };
    }

    /// <summary>
    /// Lines such as "- [urgent] Rust", which look like a topic and would never be ranked. Checked here and not in the
    /// parser, so that a stored list is ranked as before.
    /// </summary>
    private static IEnumerable<string> NotTopics(string text) => text.Split('\n')
        .Select((line, i) => (Line: line, Number: i + 1))
        .Where(l => LooksLikeTopic().IsMatch(l.Line) && InterestsParser.Parse(l.Line).Topics.Count == 0)
        .Take(_maxNotTopics)
        .Select(l => string.Create(CultureInfo.InvariantCulture,
            $"Line {l.Number} starts like a topic but isn’t one. Write it like “- [high] Topic: details”."));

    /// <summary>Only what a text must pass to be stored at all. For a list that is still being written.</summary>
    public static InterestsCheck CheckStorable(string? posted)
    {
        var text = (posted ?? "").Replace("\r\n", "\n", StringComparison.Ordinal);

        if (text.Length > MaxChars)
        {
            var length = text.Length.ToString("N0", CultureInfo.InvariantCulture);
            return new(text, [$"Your list is {length} characters long. The limit is 20,000, so shorten it, then save."]);
        }

        if (text.Contains('\0', StringComparison.Ordinal))
        {
            return new(text, [_nulMessage]);
        }

        return new(text, []);
    }

    /// <summary>"Not saved yet. Two things to fix:". Words up to nine, digits after.</summary>
    public static string ProblemsTitle(int count) =>
        count == 1
            ? "Not saved yet. One thing to fix:"
            : string.Create(CultureInfo.InvariantCulture,
                $"Not saved yet. {(count < _numberWords.Length ? _numberWords[count] : count.ToString(CultureInfo.InvariantCulture))} things to fix:");
}
