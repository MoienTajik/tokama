namespace Tokama.Shared.Interests;

/// <summary>The result of reading a user's interests text. Problems are for the user to fix; nothing here throws.</summary>
/// <param name="Topics">Every topic line in file order, duplicates included.</param>
/// <param name="Groups">Only groups with at least one topic line, ordered by their first topic line. Each is a digest tab.</param>
/// <param name="StackTerms">The user's production stack, used to check security picks.</param>
/// <param name="Problems">What the user has to fix, in a fixed order.</param>
public sealed record ParsedInterests(
    IReadOnlyList<InterestTopic> Topics,
    IReadOnlyList<InterestGroup> Groups,
    IReadOnlyList<string> StackTerms,
    IReadOnlyList<InterestProblem> Problems);

/// <param name="Name">The topic name as written, trimmed.</param>
/// <param name="Weight">"high", "med" or "low".</param>
/// <param name="GroupKey">The key of the heading above the line, or null when there is none.</param>
public sealed record InterestTopic(string Name, string Weight, string? GroupKey);

/// <param name="Key">At most 32 code points, unique in the file, never one of the reserved tab keys.</param>
/// <param name="Label">The heading text, cleaned and cut to 40 code points.</param>
public sealed record InterestGroup(string Key, string Label);
