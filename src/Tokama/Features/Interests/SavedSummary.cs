using System.Globalization;
using Tokama.Shared.Interests;

namespace Tokama.Features.Interests;

/// <summary>The sentence under the editor after a save: what Tokama read, and that the next digest uses it.</summary>
internal static class SavedSummary
{
    /// <param name="parsed">What was saved.</param>
    /// <param name="form">The page shows the list as a form, which has tabs and no headings.</param>
    public static string Text(ParsedInterests parsed, bool form)
    {
        var count = parsed.Topics.Count;
        var topics = count == 1 ? "1 topic" : string.Create(CultureInfo.InvariantCulture, $"{count} topics");
        var read = parsed.Groups.Count switch
        {
            >= 2 => string.Create(CultureInfo.InvariantCulture,
                $"Saved. Tokama read {topics} in {parsed.Groups.Count} tabs: {string.Join(", ", parsed.Groups.Select(g => g.Label))}."),
            1 when form => $"Saved. Tokama read {topics} in one tab: {parsed.Groups[0].Label}.",
            1 => $"Saved. Tokama read {topics} under one heading. Add a second ### heading to get tabs.",
            _ => $"Saved. Tokama read {topics}. Add ### headings above {(count == 1 ? "it" : "them")} to get tabs.",
        };

        return $"{read} Your next digest uses this list.";
    }
}
