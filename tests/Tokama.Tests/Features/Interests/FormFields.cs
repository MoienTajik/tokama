using System.Net;
using System.Text.RegularExpressions;

namespace Tokama.Tests.Features.Interests;

/// <summary>What a browser would post for the list's form on a received page, without a button.</summary>
internal static partial class FormFields
{
    public static List<KeyValuePair<string, string>> Of(string page)
    {
        var form = Form().Match(page).Value;
        var fields = new List<KeyValuePair<string, string>>();
        foreach (Match control in Control().Matches(form))
        {
            var tag = control.Groups["tag"].Value;
            var name = Attribute(tag, "name");
            if (name is null)
            {
                continue;
            }

            var content = control.Groups["content"].Value;
            var value = control.Groups["kind"].Value switch
            {
                "input" => Attribute(tag, "value") ?? "",
                "textarea" => WebUtility.HtmlDecode(content.StartsWith('\n') ? content[1..] : content),
                _ => Attribute(Option().Matches(content).Single(o => o.Value.Contains(" selected", StringComparison.Ordinal)).Value, "value")!,
            };
            fields.Add(new(name, value));
        }

        return fields;
    }

    private static string? Attribute(string tag, string name) =>
        Regex.Match(tag, $" {name}=\"([^\"]*)\"", RegexOptions.None, TimeSpan.FromSeconds(5)) is { Success: true } found
            ? WebUtility.HtmlDecode(found.Groups[1].Value)
            : null;

    [GeneratedRegex("<form id=\"interests-form\".*?</form>", RegexOptions.Singleline, 5000)]
    private static partial Regex Form();

    [GeneratedRegex("(?<tag><(?<kind>input)\\b[^>]*>)|(?<tag><(?<kind>textarea|select)\\b[^>]*>)(?<content>.*?)</\\k<kind>>", RegexOptions.Singleline, 5000)]
    private static partial Regex Control();

    [GeneratedRegex("<option[^>]*>", RegexOptions.None, 5000)]
    private static partial Regex Option();
}
