using System.Text;

namespace Tokama.Features.Fetching.Pages;

/// <summary>
/// What a robots.txt says to Tokama (RFC 9309): the groups for <c>tokama</c>, else those for <c>*</c>. The longest rule
/// that matches wins, and <c>Allow</c> wins a tie. Pure.
/// </summary>
internal sealed class RobotsRules
{
    public static readonly RobotsRules Everything = new([]);
    public static readonly RobotsRules Nothing = new([Rule.Of(false, "/")]);

    private const string _name = "tokama";
    private const int _maxRules = 2_000;

    private readonly IReadOnlyList<Rule> _rules;

    private RobotsRules(IReadOnlyList<Rule> rules)
    {
        _rules = rules;
        Size = rules.Sum(r => 150 + r.Parts.Sum(p => 40 + (2 * p.Length)));
    }

    /// <summary>What the answer costs to keep, in bytes: a short rule costs far more than its characters.</summary>
    public int Size { get; }

    /// <summary>A file with more than 2,000 rules for Tokama allows nothing.</summary>
    public static RobotsRules Parse(ReadOnlySpan<byte> file)
    {
        var mine = new List<Rule>();
        var others = new List<Rule>();
        bool named = false, forMe = false, forAll = false, inRules = true;
        foreach (var raw in Encoding.UTF8.GetString(file).TrimStart('\uFEFF').AsSpan().EnumerateLines())
        {
            var hash = raw.IndexOf('#');
            var line = hash >= 0 ? raw[..hash] : raw;
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (key.Equals("user-agent", StringComparison.OrdinalIgnoreCase))
            {
                if (inRules)
                {
                    inRules = forMe = forAll = false; // a new group
                }

                forAll |= value.SequenceEqual("*");
                forMe |= Token(value).Equals(_name, StringComparison.OrdinalIgnoreCase);
                named |= forMe;
                continue;
            }

            var allow = key.Equals("allow", StringComparison.OrdinalIgnoreCase);
            if (!allow && !key.Equals("disallow", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            inRules = true;
            if (value.IsEmpty || !(forMe || forAll))
            {
                continue;
            }

            var rule = Rule.Of(allow, value.ToString());
            if (forMe)
            {
                mine.Add(rule);
            }

            if (forAll)
            {
                others.Add(rule);
            }
        }

        var rules = named ? mine : others;
        return rules.Count > _maxRules ? Nothing : new RobotsRules(rules);
    }

    public bool Allows(Uri url)
    {
        var path = Normal(url.PathAndQuery);
        Rule? best = null;
        foreach (var rule in _rules)
        {
            if ((best is null || rule.Length > best.Length || (rule.Length == best.Length && rule.Allow)) && rule.Matches(path))
            {
                best = rule;
            }
        }

        return best?.Allow ?? true;
    }

    /// <summary>The product name at the start: letters, "-" and "_".</summary>
    private static ReadOnlySpan<char> Token(ReadOnlySpan<char> value)
    {
        var end = 0;
        while (end < value.Length && (char.IsAsciiLetter(value[end]) || value[end] is '-' or '_'))
        {
            end++;
        }

        return value[..end];
    }

    /// <summary>
    /// The one form in which a rule and an address are compared (RFC 9309, 2.2.2): escapes in capitals, none for a letter, a
    /// digit or "-._~", and all else escaped that cannot stand in an address. So are "*" and "$": a rule that means the
    /// character writes it that way.
    /// </summary>
    private static string Normal(string text)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '%' && i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 1]) && char.IsAsciiHexDigit(text[i + 2]))
            {
                var escaped = (char)Convert.ToByte(text.Substring(i + 1, 2), 16);
                sb.Append(IsUnreserved(escaped) ? escaped.ToString() : text.Substring(i, 3).ToUpperInvariant());
                i += 2;
            }
            else if (IsUnreserved(c) || ":/?#[]@!&'()+,;=".Contains(c, StringComparison.Ordinal))
            {
                sb.Append(c);
            }
            else
            {
                Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var used);
                sb.Append(Uri.EscapeDataString(rune.ToString()));
                i += used - 1;
            }
        }

        return sb.ToString();
    }

    private static bool IsUnreserved(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '.' or '_' or '~';

    /// <param name="Allow">Else the rule disallows.</param>
    /// <param name="Length">Of the rule in the form that is compared.</param>
    /// <param name="Parts">What stands between the stars.</param>
    /// <param name="ToEnd">The rule ends in "$".</param>
    private sealed record Rule(bool Allow, int Length, string[] Parts, bool ToEnd)
    {
        public static Rule Of(bool allow, string pattern)
        {
            var toEnd = pattern.EndsWith('$');
            var parts = Array.ConvertAll((toEnd ? pattern[..^1] : pattern).Split('*'), Normal);
            return new Rule(allow, parts.Sum(p => p.Length) + parts.Length - 1 + (toEnd ? 1 : 0), parts, toEnd);
        }

        public bool Matches(string path)
        {
            if (!path.StartsWith(Parts[0], StringComparison.Ordinal))
            {
                return false;
            }

            var at = Parts[0].Length;
            if (Parts.Length == 1)
            {
                return !ToEnd || at == path.Length;
            }

            // The first place of each part is enough: a later one leaves less for the parts after it.
            for (var i = 1; i < Parts.Length - 1; i++)
            {
                var found = path.IndexOf(Parts[i], at, StringComparison.Ordinal);
                if (found < 0)
                {
                    return false;
                }

                at = found + Parts[i].Length;
            }

            var last = Parts[^1];
            return ToEnd
                ? path.Length - last.Length >= at && path.EndsWith(last, StringComparison.Ordinal)
                : path.IndexOf(last, at, StringComparison.Ordinal) >= 0;
        }
    }
}
