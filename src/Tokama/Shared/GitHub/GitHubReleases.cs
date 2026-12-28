using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Versioning;

namespace Tokama.Shared.GitHub;

/// <summary>A published release. <see cref="Notes"/> is still untrusted text: plain, never markup.</summary>
public sealed record LatestRelease(AppVersion Version, DateTimeOffset PublishedAt, string Notes);

/// <summary>
/// Asks GitHub for the latest release of <see cref="SourceRepo"/>. The request goes to one fixed address and says
/// nothing about the person or the installation. The answer is untrusted: it is taken whole or not at all.
/// </summary>
public sealed partial class GitHubReleases(IHttpClientFactory clients, ILogger<GitHubReleases> logger)
{
    internal const string HttpClientName = "github.releases";

    private const int _maxNotes = 4000;

    /// <returns>null for every kind of failure.</returns>
    public async Task<LatestRelease?> LatestAsync(CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var response = await client.GetAsync(new Uri(SourceRepo.LatestReleaseApiUrl), ct);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
                if (Read(json.RootElement) is { } release)
                {
                    return release;
                }
            }

            LogRefused(logger, (int)response.StatusCode);
            return null;
        }
#pragma warning disable CA1031 // Whatever goes wrong here means "no answer"; the caller tries again tomorrow.
        catch (Exception ex) when (!ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            // The type alone: a parser's message can quote the answer.
            LogFailed(logger, ex.GetType().Name);
            return null;
        }
    }

    private static LatestRelease? Read(JsonElement root)
    {
        if (root.GetProperty("draft").ValueKind != JsonValueKind.False
            || root.GetProperty("prerelease").ValueKind != JsonValueKind.False
            || root.GetProperty("tag_name").GetString() is not ['v', .. var number]
            || AppVersion.Parse(number) is not { } version
            || !root.GetProperty("published_at").TryGetDateTimeOffset(out var published))
        {
            return null;
        }

        var notes = root.TryGetProperty("body", out var body) ? body.GetString() : null;
        return new LatestRelease(version, published.ToUniversalTime(), Plain(notes ?? ""));
    }

    /// <summary>
    /// Line breaks stay. Other control characters and the signs that turn the direction of text go, so that the notes
    /// read as they are written. At most 4,000 characters, never half of a surrogate pair.
    /// </summary>
    private static string Plain(string notes)
    {
        var plain = new StringBuilder();
        foreach (var rune in notes.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\t', ' ').EnumerateRunes())
        {
            var turnsText = rune.Value is 0x061C or 0x200E or 0x200F or (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069);
            if (turnsText || (Rune.IsControl(rune) && rune.Value != '\n'))
            {
                continue;
            }

            if (plain.Length + rune.Utf16SequenceLength > _maxNotes)
            {
                break;
            }

            plain.Append(rune.ToString());
        }

        return plain.ToString();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Check for a new version failed: the answer (status {Status}) is not a release")]
    private static partial void LogRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Check for a new version failed: {Error}")]
    private static partial void LogFailed(ILogger logger, string error);
}
