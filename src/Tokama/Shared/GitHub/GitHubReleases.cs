using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Versioning;

namespace Tokama.Shared.GitHub;

/// <summary>A published release. <see cref="Notes"/> is still untrusted text: plain, never markup.</summary>
public sealed record PublishedRelease(AppVersion Version, DateTimeOffset PublishedAt, string Notes);

/// <summary>
/// The releases of one answer, the newest version first; never empty. <see cref="More"/>: the answer was full, so there
/// may be releases that are not in it.
/// </summary>
public sealed record ReleaseList(IReadOnlyList<PublishedRelease> Releases, bool More);

/// <summary>
/// Asks GitHub for the releases of <see cref="SourceRepo"/>. The request goes to one fixed address and says nothing
/// about the person or the installation; no link to a further page is followed. The answer is untrusted: an entry that
/// is not a release as expected is left out.
/// </summary>
public sealed partial class GitHubReleases(IHttpClientFactory clients, ILogger<GitHubReleases> logger)
{
    internal const string HttpClientName = "github.releases";

    private const int _maxNotes = 4000;

    /// <returns>null for every kind of failure.</returns>
    public async Task<ReleaseList?> ListAsync(CancellationToken ct)
    {
        try
        {
            using var client = clients.CreateClient(HttpClientName);
            using var response = await client.GetAsync(new Uri(SourceRepo.ReleasesApiUrl), ct);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
                if (Read(json.RootElement) is { } list)
                {
                    return list;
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

    /// <returns>null when the answer is no list, or holds no release that can be used.</returns>
    private static ReleaseList? Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var found = new Dictionary<string, PublishedRelease>(StringComparer.Ordinal);
        foreach (var entry in root.EnumerateArray().Take(SourceRepo.ReleasesAsked))
        {
            if (Entry(entry) is { } release)
            {
                found.TryAdd(release.Version.ToString(), release);
            }
        }

        return found.Count == 0
            ? null
            : new ReleaseList(
                [.. found.Values.OrderByDescending(r => r.Version, AppVersion.Order)],
                root.GetArrayLength() >= SourceRepo.ReleasesAsked);
    }

    /// <returns>null for a draft, a prerelease, another kind of tag and anything that is not as expected.</returns>
    private static PublishedRelease? Entry(JsonElement entry)
    {
        try
        {
            if (entry.GetProperty("draft").ValueKind != JsonValueKind.False
                || entry.GetProperty("prerelease").ValueKind != JsonValueKind.False
                || entry.GetProperty("tag_name").GetString() is not ['v', .. var number]
                || AppVersion.Parse(number) is not { } version
                || !entry.GetProperty("published_at").TryGetDateTimeOffset(out var published)
                // A date at the end of the calendar can't be shown in every time zone.
                || published.UtcDateTime.Year is < 2020 or > 2100)
            {
                return null;
            }

            var notes = entry.TryGetProperty("body", out var body) ? body.GetString() : null;
            return new PublishedRelease(version, published.ToUniversalTime(), Plain(notes ?? ""));
        }
        // A missing field, a value of another kind, or half a character in a text.
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Check for a new version failed: the answer (status {Status}) is not a list of releases")]
    private static partial void LogRefused(ILogger logger, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Check for a new version failed: {Error}")]
    private static partial void LogFailed(ILogger logger, string error);
}
