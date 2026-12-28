using System.Globalization;
using Tokama.Features.Schedules;

namespace Tokama.Tests.Features.Schedules;

public sealed class ScheduleCostTests
{
    private const string _again = " Running digests less often saves less than it seems: each digest then has more to read.";

    [Theory]
    [InlineData(7, 1, 30)] // every morning
    [InlineData(5, 2, 43)] // weekdays, twice
    [InlineData(1, 1, 4)] // Sundays
    [InlineData(3, 2, 26)]
    public void Runs_a_month_count_30_days(int days, int times, int runs) => Assert.Equal(runs, ScheduleCost.RunsAMonth(days, times));

    [Theory]
    [InlineData(0, "0", 30, "What your digests cost appears here after the first one.")]
    [InlineData(1, "0.214", 30, "Your first digest cost about $0.21. At your saved schedule that is about $6 a month.")]
    [InlineData(10, "0.21", 30, "Your last 10 digests cost about $0.21 each. At your saved schedule that is about $6 a month." + _again)]
    [InlineData(2, "0.21", null, "Your last 2 digests cost about $0.21 each.")]
    [InlineData(1, "0.21", null, "Your first digest cost about $0.21.")]
    [InlineData(1, "0.004", null, "Your first digest cost less than $0.01.")]
    [InlineData(1, "0.005", null, "Your first digest cost about $0.01.")]
    [InlineData(1, "12.5", null, "Your first digest cost about $12.50.")]
    [InlineData(1, "0.028", 30, "Your first digest cost about $0.03. At your saved schedule that is less than $1 a month.")] // 0.84
    [InlineData(1, "0.3725", 4, "Your first digest cost about $0.37. At your saved schedule that is about $1 a month.")] // 1.49
    [InlineData(1, "0.05", 30, "Your first digest cost about $0.05. At your saved schedule that is about $2 a month.")] // 1.50
    public void The_sentence_says_what_is_known(int digests, string each, int? runs, string expected) =>
        Assert.Equal(expected, ScheduleCost.Text([.. Enumerable.Repeat(decimal.Parse(each, CultureInfo.InvariantCulture), digests)], runs));
}
