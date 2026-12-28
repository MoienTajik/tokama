using Tokama.Shared.Text;

namespace Tokama.Tests.Shared.Text;

public sealed class ReadSentenceTests
{
    [Theory]
    [InlineData(86, 86, 0, 8, 7, "Tokama read 86 new articles from 8 feeds and picked 7.")]
    [InlineData(1, 1, 0, 1, 1, "Tokama read 1 new article from 1 feed and picked 1.")]
    [InlineData(612, 400, 212, 8, 7, "Tokama read 400 of 612 new articles from 8 feeds and picked 7.")]
    [InlineData(86, 86, 0, 0, 2, "Tokama read 86 new articles and picked 2.")]
    public void The_sentence_counts_what_was_read(int inWindow, int considered, int dropped, int feeds, int picks, string expected) =>
        Assert.Equal(expected, ReadSentence.Summary(inWindow, considered, dropped, feeds, picks));
}
