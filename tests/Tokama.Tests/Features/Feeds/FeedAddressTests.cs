using Tokama.Features.Feeds;

namespace Tokama.Tests.Features.Feeds;

public sealed class FeedAddressTests
{
    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("  example.com/blog ", "https://example.com/blog")]
    [InlineData("//x.example/f", "https://x.example/f")]
    [InlineData("HTTP://x.example", "http://x.example/")]
    [InlineData("https://x.example/feed?a=1", "https://x.example/feed?a=1")]
    [InlineData("example.com:8080/feed", "https://example.com:8080/feed")]
    [InlineData("localhost:8080", "https://localhost:8080/")]
    [InlineData("freshrss:8080/feed", "https://freshrss:8080/feed")]
    public void A_web_address_is_accepted(string input, string expected)
    {
        var (url, error) = FeedAddress.Parse(input);

        Assert.Null(error);
        Assert.Equal(expected, url!.AbsoluteUri);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript:alert(1)")]
    [InlineData("data:text/html,x")]
    [InlineData("file:///etc/passwd")]
    [InlineData("feed://old.example/rss")]
    [InlineData("ftp://x.example")]
    [InlineData("mailto:a@b.c")]
    [InlineData("freshrss:8080x")]
    [InlineData("https://u:p@x.example/")]
    [InlineData(@"C:\feeds\a.xml")]
    [InlineData("exa\tmple.com")]
    [InlineData("https://")]
    public void Anything_else_is_refused(string input)
    {
        var (url, error) = FeedAddress.Parse(input);

        Assert.Null(url);
        Assert.Equal(FeedAddressError.Refused, error);
    }

    [Theory]
    [InlineData("192.168.1.20:8080/feed", "http://192.168.1.20:8080/feed")]
    [InlineData("nas", "http://nas/")]
    [InlineData("//nas/f", "http://nas/f")]
    [InlineData("[fd00::5]:8080", "http://[fd00::5]:8080/")]
    [InlineData("https://nas/f", "https://nas/f")]
    public void At_home_an_address_without_a_scheme_is_http(string input, string expected) =>
        Assert.Equal(expected, FeedAddress.AtHome(input, FeedAddress.Parse(input).Url!).AbsoluteUri);

    [Fact]
    public void An_input_over_the_limit_is_refused() =>
        Assert.Equal(FeedAddressError.Refused, FeedAddress.Parse("example.com/" + new string('a', 2049)).Error);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Nothing_is_empty(string? input) =>
        Assert.Equal(FeedAddressError.Empty, FeedAddress.Parse(input).Error);
}
