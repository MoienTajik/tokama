using System.Globalization;

namespace Tokama.Shared.Scheduling;

/// <summary>One option of the time zone picker.</summary>
internal sealed record TimeZoneOption(string Id, string Text, bool Selected);

/// <summary>The options of one region, the first segment of their ids.</summary>
internal sealed record TimeZoneGroup(string Label, IReadOnlyList<TimeZoneOption> Options);

/// <summary><see cref="Top"/> holds the ids without a region, above the groups.</summary>
internal sealed record TimeZoneList(IReadOnlyList<TimeZoneOption> Top, IReadOnlyList<TimeZoneGroup> Groups);

/// <summary>What the time zone list on the Schedule page and on setup offers, and in which words.</summary>
internal static class TimeZoneOptions
{
    /// <summary>The picker for <paramref name="selected"/> at <paramref name="now"/>. A valid id that is not in <see cref="ScheduleMath.TimeZoneIds"/> is added as one more option.</summary>
    public static TimeZoneList Build(string selected, DateTimeOffset now)
    {
        IEnumerable<string> ids = ScheduleMath.TimeZoneIds;
        if (ScheduleMath.IsValidTimeZone(selected) && !ids.Contains(selected, StringComparer.Ordinal))
        {
            ids = ids.Append(selected);
        }

        var byRegion = ids.ToLookup(Region, StringComparer.Ordinal);
        var top = byRegion[""]
            .OrderBy(id => id != "UTC")
            .ThenBy(id => id, StringComparer.Ordinal)
            .Select(id => new TimeZoneOption(id, id, id == selected))
            .ToList();
        var groups = byRegion
            .Where(region => region.Key.Length > 0)
            .OrderBy(region => region.Key, StringComparer.Ordinal)
            .Select(region => new TimeZoneGroup(
                region.Key,
                [.. region.Select(id => new TimeZoneOption(id, Text(id, now), id == selected)).OrderBy(o => o.Text, StringComparer.OrdinalIgnoreCase)]))
            .ToList();
        return new TimeZoneList(top, groups);
    }

    private static string Region(string id) => id.IndexOf('/', StringComparison.Ordinal) is var slash and >= 0 ? id[..slash] : "";

    /// <summary>The place an id names: <c>Amsterdam</c>, <c>Knox, Indiana</c>, <c>UTC</c>.</summary>
    public static string City(string id)
    {
        var parts = id.Replace('_', ' ').Split('/');
        return parts.Length > 2 ? $"{parts[^1]}, {parts[1]}" : parts[^1];
    }

    /// <summary>The city first, so that type-ahead finds it: <c>Knox, Indiana (UTC−6)</c>.</summary>
    private static string Text(string id, DateTimeOffset now)
    {
        var city = City(id);
        var offset = ScheduleMath.ToLocal(id, now).Offset;
        var sign = offset < TimeSpan.Zero ? "\u2212" : "+";
        var minutes = offset.Minutes == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $":{Math.Abs(offset.Minutes):00}");
        return string.Create(CultureInfo.InvariantCulture, $"{city} (UTC{sign}{Math.Abs(offset.Hours)}{minutes})");
    }
}
