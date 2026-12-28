using Tokama.Shared.Text;

namespace Tokama.Tests.Shared.Text;

public sealed class CanonicalUrlTests
{
    [Theory]
    [InlineData("HTTP://Example.COM/Feed", "http://example.com/Feed")]
    [InlineData("https://example.com:443/f", "https://example.com/f")]
    [InlineData("http://example.com:80/f", "http://example.com/f")]
    [InlineData("https://example.com:8443/f", "https://example.com:8443/f")]
    [InlineData("http://example.com:443/f", "http://example.com:443/f")]
    [InlineData("https://example.com/f?utm_source=x&b=1#top", "https://example.com/f?utm_source=x&b=1")]
    [InlineData("https://example.com/f/", "https://example.com/f/")]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("https://bücher.example/", "https://xn--bcher-kva.example/")]
    [InlineData("http://[2001:db8::1]/f", "http://[2001:db8::1]/f")]
    [InlineData("http://[2001:DB8::1]:8080/f", "http://[2001:db8::1]:8080/f")]
    [InlineData("https://example.com/a%2Fb", "https://example.com/a%2Fb")]
    public void ForFeed_gives_one_stored_form(string input, string expected) =>
        Assert.Equal(expected, CanonicalUrl.ForFeed(new Uri(input)));

    [Theory]
    [InlineData("https://user:pw@example.com/f")]
    [InlineData("https://user@example.com/f")]
    [InlineData("ftp://example.com/f")]
    [InlineData("mailto:a@example.com")]
    public void ForFeed_refuses_user_info_and_other_schemes(string input) =>
        Assert.Throws<ArgumentException>(() => CanonicalUrl.ForFeed(new Uri(input)));

    // Uri parses these hosts and only fails when it has to give their ASCII form.
    [Theory]
    [InlineData("https://\u00AD.example/f")] // soft hyphen: the label is empty
    [InlineData("https://\uFFFD.example/f")] // what a wrongly decoded byte leaves behind
    [InlineData("https://\u2028.example/f")]
    public void ForFeed_refuses_a_host_with_no_ascii_form(string input) =>
        Assert.Throws<ArgumentException>(() => CanonicalUrl.ForFeed(new Uri(input)));

    [Fact]
    public void ForFeed_refuses_a_relative_address() =>
        Assert.Throws<ArgumentException>(() => CanonicalUrl.ForFeed(new Uri("/f", UriKind.Relative)));
}
