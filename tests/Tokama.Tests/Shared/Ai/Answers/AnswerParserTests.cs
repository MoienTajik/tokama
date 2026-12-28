using System.Text.Json;
using Tokama.Shared.Ai.Answers;

namespace Tokama.Tests.Shared.Ai.Answers;

public sealed class AnswerParserTests
{
    private const string _doc = "{\"picks\": [], \"date\": \"d\"}";

    public static TheoryData<string, int> Accepted() => new()
    {
        { _doc, 0 },
        { "```json\n" + _doc + "\n```\n", 0 },
        { "Here you go: " + _doc + " Done.", 0 },
        { "```\n" + _doc + "\n```", 0 },
        { "  \n" + _doc + "\n  ", 0 },
        { "Sure!\n```json\n" + _doc + "\n```", 0 },
        { "```json\n{\"picks\":[1]}\n``` and {\"picks\": 2}", 1 },
        { "{\"picks\": 3, \"picks\": []}", 0 },
    };

    [Theory]
    [MemberData(nameof(Accepted))]
    public void Extract_finds_the_picks_object(string text, int pickCount)
    {
        using var doc = AnswerParser.Extract(text, "picks");
        Assert.Equal(pickCount, doc.RootElement.GetProperty("picks").GetArrayLength());
    }

    [Theory]
    [InlineData("")]
    [InlineData("no json")]
    [InlineData("[]")]
    [InlineData("{\"picks\": 3}")]
    [InlineData("{broken")]
    [InlineData("{\"pick\": []}")]
    [InlineData("null")]
    [InlineData("```json\n[]\n```")]
    [InlineData("{\"picks\": [], \"picks\": 3}")]
    [InlineData("a {\"picks\":[]} b {\"x\":1}")]
    public void Extract_refuses_text_without_a_picks_list_and_says_nothing_about_it(string text)
    {
        var ex = Assert.Throws<BadModelAnswerException>(() => AnswerParser.Extract(text, "picks"));
        Assert.Equal(BadModelAnswerException.FixedMessage, ex.Message);
    }

    [Fact]
    public void A_lone_surrogate_key_after_picks_is_refused()
    {
        var ex = Assert.Throws<BadModelAnswerException>(() => AnswerParser.Extract("{\"picks\":[],\"\\ud800\":1}", "picks"));
        Assert.Equal(BadModelAnswerException.FixedMessage, ex.Message);
    }

    [Fact]
    public void An_unclosed_code_fence_followed_by_many_newlines_is_refused_quickly()
    {
        var text = "```" + new string('\n', 200_000);
        var watch = System.Diagnostics.Stopwatch.StartNew();

        Assert.Throws<BadModelAnswerException>(() => AnswerParser.Extract(text, "picks"));

        Assert.True(watch.ElapsedMilliseconds < 200, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Extract_does_not_throw_on_a_lone_surrogate_in_the_text()
    {
        Assert.Throws<BadModelAnswerException>(() => AnswerParser.Extract("\ud800 {broken", "picks"));
        using var doc = AnswerParser.Extract("{\"picks\": [], \"headline\": \"\\ud800\"}", "picks");
        Assert.Equal(JsonValueKind.Array, doc.RootElement.GetProperty("picks").ValueKind);
    }
}
