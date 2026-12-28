using NodaTime;
using NodaTime.TimeZones;

namespace Tokama.Shared.Scheduling;

/// <summary>
/// Schedule arithmetic: which instant is the next digest slot for a time zone, a set of weekdays and a set of times.
/// This is the only code that uses NodaTime (<c>ArchitectureTests</c> enforces it). Zone rules come from NodaTime's
/// bundled TZDB, so results do not depend on the tzdata of the container. A government's rule change reaches Tokama
/// through a NodaTime update. Public signatures use only <see cref="string"/>, <see cref="int"/>, <see cref="TimeOnly"/>
/// and <see cref="DateTimeOffset"/>.
/// </summary>
public static class ScheduleMath
{
    /// <summary>A local time that happens twice takes the earlier instant. A local time that does not exist takes the first instant after the gap.</summary>
    private static readonly ZoneLocalMappingResolver _resolver =
        Resolvers.CreateMappingResolver(Resolvers.ReturnEarlier, Resolvers.ReturnStartOfIntervalAfter);

    private static readonly IDateTimeZoneProvider _tzdb = DateTimeZoneProviders.Tzdb;

    private static readonly HashSet<string> _ids = new(_tzdb.Ids, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> _idsIgnoringCase = BuildIdsIgnoringCase();

    private static readonly Lazy<IReadOnlyList<string>> _timeZoneIds = new(BuildTimeZoneIds);

    /// <summary>
    /// The earliest slot strictly after <paramref name="after"/>, as a UTC instant (offset 0, as Npgsql needs for
    /// <c>timestamptz</c>). Days are ISO weekdays, 1 = Monday to 7 = Sunday. A time that does not exist on its day
    /// (spring forward) resolves to the first instant after the gap, and two times can then be the same slot. A time
    /// that happens twice (fall back) resolves to the earlier one.
    /// </summary>
    /// <exception cref="ArgumentException">The zone is unknown, <paramref name="isoDays"/> or <paramref name="times"/> is empty, or a day is outside 1 to 7.</exception>
    public static DateTimeOffset NextDue(
        string timeZone, IReadOnlyCollection<int> isoDays, IReadOnlyCollection<TimeOnly> times, DateTimeOffset after)
    {
        var zone = Check(timeZone, isoDays, times);
        var afterInstant = Instant.FromDateTimeOffset(after);
        var first = afterInstant.InZone(zone).Date.PlusDays(-1);

        Instant? best = null;
        foreach (var slot in Slots(zone, isoDays, times, first, days: 10))
        {
            if (slot > afterInstant && (best is null || slot < best))
            {
                best = slot;
            }
        }

        return (best ?? throw new InvalidOperationException("No slot found after the given instant.")).ToDateTimeOffset();
    }

    /// <summary>True when <paramref name="timeZone"/> is an id of NodaTime's TZDB, compared ordinal (<c>Europe/Amsterdam</c>, not <c>europe/amsterdam</c>).</summary>
    public static bool IsValidTimeZone(string? timeZone) => timeZone is not null && _ids.Contains(timeZone);

    /// <summary>
    /// The TZDB spelling of a time zone typed by a person, or null. The input is trimmed; null, empty or longer than
    /// 64 characters gives null; an exact match wins, then a match ignoring case. Links are not replaced by their
    /// target: <c>Europe/Amsterdam</c> stays itself (since tzdb 2022b it can be a link to <c>Europe/Brussels</c>), and
    /// old names a browser reports, such as <c>Asia/Calcutta</c>, stay as given.
    /// </summary>
    public static string? NormalizeTimeZone(string? input)
    {
        var id = input?.Trim();
        if (string.IsNullOrEmpty(id) || id.Length > 64)
        {
            return null;
        }

        return _ids.Contains(id) ? id : _idsIgnoringCase.GetValueOrDefault(id);
    }

    /// <summary>The same instant as <paramref name="instant"/>, carrying the offset the zone has at that instant. The wall-clock words read it.</summary>
    /// <exception cref="ArgumentException">The zone is unknown.</exception>
    public static DateTimeOffset ToLocal(string timeZone, DateTimeOffset instant) =>
        Instant.FromDateTimeOffset(instant).InZone(Zone(timeZone)).ToDateTimeOffset();

    /// <summary>The ids to offer in a time zone picker: the places of zone.tab (about 400) and <c>UTC</c>, sorted ordinal. Every one is valid for <see cref="IsValidTimeZone"/>.</summary>
    public static IReadOnlyList<string> TimeZoneIds => _timeZoneIds.Value;

    private static DateTimeZone Zone(string timeZone) =>
        (timeZone is null ? null : _tzdb.GetZoneOrNull(timeZone))
            ?? throw new ArgumentException($"Unknown time zone '{timeZone}'.", nameof(timeZone));

    private static DateTimeZone Check(string timeZone, IReadOnlyCollection<int> isoDays, IReadOnlyCollection<TimeOnly> times)
    {
        ArgumentNullException.ThrowIfNull(isoDays);
        ArgumentNullException.ThrowIfNull(times);
        var zone = Zone(timeZone);
        if (isoDays.Count == 0 || isoDays.Any(d => d is < 1 or > 7))
        {
            throw new ArgumentException("Days must be a non-empty set of ISO weekdays, 1 to 7.", nameof(isoDays));
        }

        if (times.Count == 0)
        {
            throw new ArgumentException("Times must not be empty.", nameof(times));
        }

        return zone;
    }

    /// <summary>The resolved instant of every configured time on every configured weekday, for <paramref name="days"/> local dates from <paramref name="first"/>.</summary>
    private static IEnumerable<Instant> Slots(
        DateTimeZone zone, IReadOnlyCollection<int> isoDays, IReadOnlyCollection<TimeOnly> times, LocalDate first, int days)
    {
        for (var i = 0; i < days; i++)
        {
            var date = first.PlusDays(i);
            if (!isoDays.Contains((int)date.DayOfWeek))
            {
                continue;
            }

            foreach (var time in times)
            {
                yield return zone.ResolveLocal(date.At(LocalTime.FromTicksSinceMidnight(time.Ticks)), _resolver).ToInstant();
            }
        }
    }

    private static Dictionary<string, string> BuildIdsIgnoringCase()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in _tzdb.Ids)
        {
            map.TryAdd(id, id);
        }

        return map;
    }

    private static List<string> BuildTimeZoneIds()
    {
        var places = TzdbDateTimeZoneSource.Default.ZoneLocations?.Select(l => l.ZoneId) ?? _tzdb.Ids;
        var ids = places.Where(_ids.Contains).Append("UTC").Distinct(StringComparer.Ordinal).ToList();
        ids.Sort(StringComparer.Ordinal);
        return ids;
    }
}
