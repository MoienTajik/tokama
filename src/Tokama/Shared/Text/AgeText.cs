using System.Globalization;

namespace Tokama.Shared.Text;

/// <summary>How long ago something was, and a date, in the words of the lists. Dates are UTC.</summary>
internal static class AgeText
{
    /// <summary><c>5 min ago</c>, <c>2 h ago</c>, <c>yesterday</c>, <c>3 days ago</c>; null from a week on.</summary>
    public static string? Recent(TimeSpan age)
    {
        if (age < TimeSpan.FromHours(1))
        {
            return FormattableString.Invariant($"{Math.Max(1, (int)age.TotalMinutes)} min ago");
        }

        if (age < TimeSpan.FromDays(1))
        {
            return FormattableString.Invariant($"{(int)age.TotalHours} h ago");
        }

        if (age < TimeSpan.FromDays(2))
        {
            return "yesterday";
        }

        return age < TimeSpan.FromDays(7) ? FormattableString.Invariant($"{(int)age.TotalDays} days ago") : null;
    }

    /// <summary><c>d MMMM</c>, plus the year when <paramref name="withYear"/> and it is not this year's.</summary>
    public static string Date(DateTimeOffset value, DateTimeOffset now, bool withYear = true)
    {
        var utc = value.UtcDateTime;
        var format = withYear && utc.Year != now.UtcDateTime.Year ? "d MMMM yyyy" : "d MMMM";
        return utc.ToString(format, CultureInfo.InvariantCulture);
    }
}
