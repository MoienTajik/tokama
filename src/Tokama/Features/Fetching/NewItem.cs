using Tokama.Shared.Text;

namespace Tokama.Features.Fetching;

/// <summary>One row for <c>items</c>. Every string has been through <see cref="DbText"/>.</summary>
internal sealed record NewItem(
    string Guid,
    string? Url,
    string? CanonicalUrl,
    string? Author,
    string Title,
    string Text,
    DateTimeOffset PublishedAt,
    byte[] ContentHash);
