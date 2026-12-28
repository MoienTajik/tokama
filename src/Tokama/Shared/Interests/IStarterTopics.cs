namespace Tokama.Shared.Interests;

/// <summary>A chosen starter tag, as the interests list sees it: its heading and its topic lines.</summary>
public sealed record StarterTag(string Key, string Label, string Topics);

/// <summary>Ready-made topics for the interests list. Implemented by Tags.</summary>
public interface IStarterTopics
{
    /// <summary>The chosen tags that have topics, in the order they are offered.</summary>
    Task<IReadOnlyList<StarterTag>> ChosenAsync(CancellationToken ct);
}
