using System.Globalization;
using Tokama.Shared.Text;

namespace Tokama.Features.ApiKeys;

/// <summary>The line of the working card about what the digests cost, by calendar month in UTC, as the bill is cut.</summary>
public static class SpendText
{
    /// <summary>Null when nothing was spent in either month.</summary>
    public static string? Line(decimal thisMonth, decimal lastMonth, DateTimeOffset now, string vendor)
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
        return $"Digests cost {spent}. Your {vendor} bill has the exact amount.";
    }
}
