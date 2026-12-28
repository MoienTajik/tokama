namespace Tokama.Features.Interests;

/// <summary>
/// The list a new user starts from: the sample of board frame 5, or the topics of the tags they follow. Both are
/// written by <see cref="InterestsLayout"/>, so both open in the form.
/// </summary>
internal static class InterestsTemplate
{
    public static readonly string Text = InterestsLayout.Write(new(
        "",
        "",
        [
            new("Home",
            [
                new("Home energy", "high", "heat pumps, insulation, real bills from real houses"),
                new("Product recalls", "high", "anything I might own"),
            ]),
            new("Running", [new("Marathon training", "med", "studies and plans, not gear reviews")]),
            new("Cooking",
            [
                new("Bread baking", "med", "technique over recipes"),
                new("Kitchen tools", "low", "only when they replace something"),
            ]),
        ],
        "", "", ""));

    /// <summary>
    /// The list of a reader who follows tags and has not saved one: their topics, in order while they fit. Both lists
    /// leave "Who I am" and "Skip" empty, so that the ranking never reads somebody else's words.
    /// </summary>
    public static string For(IEnumerable<InterestsTab> tags)
    {
        var rows = 0;
        return InterestsLayout.Write(new(
            "", "", [.. tags.TakeWhile(t => (rows += t.Topics.Count) <= InterestsDocument.MaxTopics)], "", "", ""));
    }
}
