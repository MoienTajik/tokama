using Tokama.Shared.Interests;

namespace Tokama.Features.Interests;

/// <summary>Puts the ready-made topics of a followed tag into a list. Only text: nothing is read or saved here.</summary>
internal static class StarterTopics
{
    public static string Block(string label, string topics) => $"### {label}\n{topics}";

    /// <summary>
    /// Whether a tag's button is offered, and its press does anything: only when the longer list is not one a save
    /// would refuse because of what was added.
    /// </summary>
    /// <param name="tabs">The tab names of the list as shown.</param>
    /// <param name="topics">Its topic names.</param>
    public static bool CanAdd(IReadOnlyCollection<string> tabs, IReadOnlyCollection<string> topics, InterestsTab tag) =>
        !tabs.Contains(tag.Label, StringComparer.OrdinalIgnoreCase)
        && !tag.Topics.Any(row => topics.Contains(row.Name, StringComparer.OrdinalIgnoreCase))
        && tabs.Count < InterestsDocument.MaxTabs
        && topics.Count + tag.Topics.Count <= InterestsDocument.MaxTopics;

    /// <summary>
    /// Puts the block before the first line starting with <c>#</c> that follows the last topic line, so that it lands
    /// among the topics and not under a later section; without such a line at the end. The parser alone says what a
    /// topic line is.
    /// </summary>
    public static string Insert(string text, string block)
    {
        var lines = text.Split('\n');
        var lastTopic = Array.FindLastIndex(lines, line => InterestsParser.Parse(line).Topics.Count > 0);
        var next = lastTopic < 0 ? -1 : Array.FindIndex(lines, lastTopic + 1, line => line.StartsWith('#'));
        var at = next < 0 ? lines.Length : next;
        string[] parts = [string.Join('\n', lines[..at]).TrimEnd(), block, string.Join('\n', lines[at..])];
        return string.Join("\n\n", parts.Where(part => part.Length > 0));
    }
}
