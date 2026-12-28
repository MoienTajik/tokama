using Tokama.Shared.Interests;

namespace Tokama.Features.Interests;

/// <summary>What the form shows and posts. Only the text it is written to is stored (<see cref="InterestsLayout"/>).</summary>
public sealed record InterestsDocument(
    string About, string Stack, IReadOnlyList<InterestsTab> Tabs, string Skip, string WorthReading, string Preferences)
{
    public const int MaxTabs = InterestsParser.MaxTabs;

    public const int MaxTopics = 100;

    /// <summary>Topic rows on the form, empty ones included.</summary>
    public int Rows => Tabs.Sum(t => t.Topics.Count);
}

/// <summary>One tab of the digest and one card of the form.</summary>
public sealed record InterestsTab(string Label, IReadOnlyList<InterestsTopicRow> Topics);

/// <param name="Name">What the ranking calls the topic.</param>
/// <param name="Weight">"high", "med" or "low".</param>
/// <param name="Details">What the reader wants from it; may be empty.</param>
public sealed record InterestsTopicRow(string Name, string Weight, string Details)
{
    /// <summary>A row the reader never filled in. It is not written and is no error.</summary>
    public bool IsBlank => Name.Length == 0 && Details.Length == 0;
}
