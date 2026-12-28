using Tokama.Shared.Ai.Answers;

namespace Tokama.Tests.Shared.Ai.Answers;

public sealed class QuoteMatcherTests
{
    private const string _z = "CISA added an Azure Functions flaw to its catalog. Attackers exploited it to protect nothing, data.";
    private const string _t = "Big news about agents";

    public static TheoryData<string, string, string, bool> Cases() => new()
    {
        { _t, _z, "CISA added an Azure Functions", true },
        { _t, _z, "to protect nothing, data", true },
        { _t, _z, "to protect nothing, data.", true },
        { _t, _z, "\"CISA added an Azure\"", true },
        { _t, _z, "about agents CISA added", false },
        { _t, _z, "SA added an Az", false },
        { _t, _z, "cisa ADDED an azure", true },
        { _t, _z, "CISA  added\n an   Azure", true },
        { "Big news about agents today", "x", "big news about agents", true },
        { "t", "We built an evaluation harness for agents", "We built an evaluat", false },
        { "t", "It’s a “real” fix — finally shipped to users", "It's a \"real\" fix - finally", true },
        { "t", "It's a \"real\" fix - finally shipped", "It’s a “real” fix — finally", true },
        { "t", "Le café résumé est très bon pour les équipes", "café résumé est très", true },
        { "t", "Le café résumé est très bon", "cafe résumé est très", false },
        { "t", "研究 人员 发布 了 新的 评估 方法", "人员 发布 了 新的", true },
        { "t", "研究人员 发布 了 新的 评估", "人员 发布 了 新的", false },
        { "t", "DIE STRASSE IST HEUTE GESPERRT", "die straße ist heute", true },
        { "t", "and she said cafe\u0301 is open", "and she said cafe", true },
        { "t", "co_op members vote today", "op members vote today", false },
        { "t", "price is $5 (approx) for all", "price is $5 (approx", true },
        { "t", "a.b.c d e f g.", ". . . .", false },
        { "t", "\U00020000ab cd ef gh", "ab cd ef gh", false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_quote_counts_only_as_whole_words_in_the_title_or_the_summary(
        string title, string summary, string quote, bool expected) =>
        Assert.Equal(expected, QuoteMatcher.QuoteFound(title, summary, quote));

    [Theory]
    [InlineData("", 0)]
    [InlineData("* * * *", 0)]
    [InlineData("_ __ _ __", 0)]
    [InlineData("🚀 🚀 🚀 🚀", 0)]
    [InlineData("| Name | Value", 2)]
    [InlineData("CISA added an Azure", 4)]
    [InlineData("Tom & Jerry are back", 4)]
    [InlineData("C# and .NET 10", 4)]
    [InlineData("état 2025 人工智能 x_y", 4)]
    public void Only_tokens_with_a_letter_or_a_number_count_as_words(string text, int expected) =>
        Assert.Equal(expected, TextNorm.RealWordCount(text));

    [Theory]
    [InlineData("", false)]
    [InlineData("1 2 3 4", false)]
    [InlineData("2024 2025 10 5", false)]
    [InlineData("Ⅻ ① １ ½", false)]
    [InlineData("1 2 Next", false)]
    [InlineData("1 2 3 4 Next", true)]
    [InlineData("1 2 3 Next", true)]
    [InlineData("Python 3.13 is out", true)]
    [InlineData("2024 年 10 月", true)]
    [InlineData("ǀ 1 2 3", true)]
    public void A_quote_needs_four_words_and_a_letter(string text, bool expected) =>
        Assert.Equal(expected, TextNorm.IsEvidenceText(text));
}
