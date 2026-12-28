namespace Tokama.Shared.Feeds;

/// <summary>A parsed feed. Every string is untrusted text that has been through <c>HtmlText</c>, never markup to render.</summary>
/// <param name="Title">Plain text, at most 300 characters, or null.</param>
/// <param name="SiteUrl">An absolute http or https address, or null.</param>
/// <param name="Entries">At most <see cref="FeedParser.MaxEntries"/>, in document order.</param>
public sealed record ParsedFeed(FeedFormat Format, string? Title, Uri? SiteUrl, IReadOnlyList<ParsedEntry> Entries);
