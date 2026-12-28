using System.Globalization;
using Tokama.Shared.Text;

namespace Tokama.Features.Schedules;

/// <summary>
/// What the reader's own digests cost, and what that comes to a month at the saved schedule. No other reader's digests
/// count: with few readers, a number across them would be one stranger's cost.
/// </summary>
public static class ScheduleCost
{
    /// <summary>The newest ok digests the mean is taken over.</summary>
    public const int Digests = 10;

    /// <summary>How often a schedule runs in 30 days, rounded: 30 every morning, 4 on Sundays.</summary>
    public static int RunsAMonth(int days, int times) => (int)Math.Round(days * times * 30 / 7m, MidpointRounding.AwayFromZero);

    /// <param name="costs">What the newest ok digests cost, at most <see cref="Digests"/> of them.</param>
    /// <param name="runsAMonth">Of the saved schedule; null when there is none.</param>
    public static string Text(IReadOnlyCollection<decimal> costs, int? runsAMonth)
    {
        ArgumentNullException.ThrowIfNull(costs);
        if (costs.Count == 0)
        {
            return "What your digests cost appears here after the first one.";
        }

        var each = costs.Average();
        var text = costs.Count == 1
            ? $"Your first digest cost {Dollars.AboutCents(each)}."
            : $"Your last {costs.Count} digests cost {Dollars.AboutCents(each)} each.";
        if (runsAMonth is not { } runs)
        {
            return text;
        }

        var month = each * runs;
        var whole = month < 1
            ? "less than $1"
            : "about $" + Math.Round(month, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture);
        text += $" At your saved schedule that is {whole} a month.";
        return costs.Count == 1
            ? text
            : text + " Running digests less often saves less than it seems: each digest then has more to read.";
    }
}
