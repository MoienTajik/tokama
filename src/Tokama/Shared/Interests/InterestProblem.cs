namespace Tokama.Shared.Interests;

/// <summary>Something the reader has to fix before a list can be saved.</summary>
/// <param name="Kind">One of the constants here, so that a page can put the problem on its field.</param>
/// <param name="Subject">The first spelling of a topic that appears twice, or the first topic that needs the products.</param>
/// <param name="Message">The sentence for a reader who edits the text.</param>
public sealed record InterestProblem(string Kind, string? Subject, string Message)
{
    public const string NoTopics = "no_topics";
    public const string DuplicateTopic = "duplicate_topic";
    public const string StackMissing = "stack_missing";
    public const string TooManyTabs = "too_many_tabs";
}
