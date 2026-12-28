using Tokama.Shared.Text;

namespace Tokama.Tests.Shared.Text;

public sealed class ItemUrlTests
{
    [Theory]
    [InlineData("HTTPS://Example.COM/Path?utm_source=x&id=1#frag", "https://example.com/Path?id=1")]
    [InlineData("https://a.example/p?utm_source=x", "https://a.example/p")]
    [InlineData("https://a.example/p/", "https://a.example/p")]
    [InlineData("http://a.example:80/x", "http://a.example/x")]
    [InlineData("http://a.example:8443/x", "http://a.example:8443/x")]
    [InlineData("https://a.example", "https://a.example/")]
    [InlineData("https://a.example/", "https://a.example/")]
    [InlineData("https://a.example/a//", "https://a.example/a")]
    [InlineData("https://a.example/p?fbclid=1", "https://a.example/p")]
    [InlineData("https://a.example/p?gclid=1", "https://a.example/p")]
    [InlineData("https://a.example/p?mc_cid=1&mc_eid=2", "https://a.example/p")]
    [InlineData("https://a.example/p?ref=1", "https://a.example/p")]
    [InlineData("https://a.example/p?Ref=1", "https://a.example/p")]
    [InlineData("https://a.example/p?UTM_Medium=1", "https://a.example/p")]
    [InlineData("https://a.example/p?utm%5Fsource=1", "https://a.example/p")]
    [InlineData("https://a.example/p?referrer=1", "https://a.example/p?referrer=1")]
    [InlineData("https://a.example/p?refx=1", "https://a.example/p?refx=1")]
    [InlineData("https://a.example/p?xutm_a=1", "https://a.example/p?xutm_a=1")]
    [InlineData("https://a.example/p?b=2&utm_x=1&a=1", "https://a.example/p?b=2&a=1")]
    [InlineData("https://a.example/p?a=%20b&&c", "https://a.example/p?a=%20b&c")]
    [InlineData("https://a.example/Case/caf%C3%A9", "https://a.example/Case/caf%C3%A9")]
    public void Links_to_one_page_share_one_form(string link, string expected) =>
        Assert.Equal(expected, ItemUrl.Canonical(new Uri(link)));

    [Theory]
    [InlineData("ftp://a.example/x")]
    [InlineData("https://user:pw@a.example/x")]
    [InlineData("mailto:a@a.example")]
    public void Other_links_give_null(string link) => Assert.Null(ItemUrl.Canonical(new Uri(link)));

    [Fact]
    public void No_link_gives_null() => Assert.Null(ItemUrl.Canonical(null));
}
