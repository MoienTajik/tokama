using System.Globalization;

namespace Tokama.Shared.Text;

/// <summary>A line of the API key page about what a slice's calls cost, by calendar month in UTC.</summary>
public static class MonthSpend
{
    /// <param name="what">The start of the sentence: <c>Books cost</c>.</param>
    /// <returns>Null when nothing was spent in either month.</returns>
    public static string? Line(string what, decimal thisMonth, decimal lastMonth, DateTimeOffset now)
    {
        if (thisMonth == 0 && lastMonth == 0)
        {
            return null;
        }

        var month = now.ToUniversalTime().ToString("MMMM", CultureInfo.InvariantCulture);
        var before = now.ToUniversalTime().AddMonths(-1).ToString("MMMM", CultureInfo.InvariantCulture);
        var spent = thisMonth == 0
            ? $"{Dollars.AboutCents(lastMonth)} in {before}, and nothing yet in {month}"
            : lastMonth == 0
                ? $"{Dollars.AboutCents(thisMonth)} so far in {month}"
                : $"{Dollars.AboutCents(thisMonth)} so far in {month}, and {Dollars.Cents(lastMonth)} in {before}";
        return $"{what} {spent}.";
    }
}
