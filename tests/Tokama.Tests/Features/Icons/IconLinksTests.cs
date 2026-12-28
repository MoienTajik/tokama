using System.Text;
using Tokama.Features.Icons;
using Tokama.Shared.Text;

namespace Tokama.Tests.Features.Icons;

public sealed class IconLinksTests
{
    private const string _favicon = "https://site.test/favicon.ico";

    [Theory]
    // A touch icon before a larger icon; then the largest size; then the page's order.
    [InlineData("<link rel=icon href=/big.png sizes=192x192><link rel=apple-touch-icon href=/touch.png>", "https://site.test/touch.png")]
    [InlineData("<link rel=apple-touch-icon-precomposed href=/touch.png>", "https://site.test/touch.png")]
    [InlineData("<link rel=icon href=/s.png sizes=16x16><link rel='shortcut icon' href=/l.png sizes='32x32 96x96'>", "https://site.test/l.png")]
    [InlineData("<link rel=icon href=/first.png><link rel=icon href=/second.png sizes=any>", "https://site.test/first.png")]
    [InlineData("<link rel=icon href=/any.png sizes=any><link rel=icon href=/s.png sizes=16x16>", "https://site.test/s.png")]
    [InlineData("<link rel=icon href=/huge.png sizes=1024x1024><link rel=icon href=/s.png sizes=16x16>", "https://site.test/s.png")]
    [InlineData("<link rel=icon href=/huge.png sizes='64x64 1024x1024'>", "https://site.test/huge.png")]
    // Passed over: SVG by type and by path, and every scheme but http and https.
    [InlineData("<link rel=icon href=/a type=image/svg+xml><link rel=icon href=/b.SVG?v=1><link rel=icon href=/c.png>", "https://site.test/c.png")]
    [InlineData("<link rel=icon href='data:,AAAA'><link rel=icon href=/c.png>", "https://site.test/c.png")]
    [InlineData("<base href='https://cdn.test/a/'><link rel=icon href=i.png>", "https://cdn.test/a/i.png")]
    public void The_best_declared_icon_comes_first_and_favicon_ico_last(string html, string best) =>
        Assert.Equal([best, _favicon], Candidates(html));

    [Theory]
    [InlineData("")]
    [InlineData("<link rel=stylesheet href=/a.css><link rel=mask-icon href=/m.png>")]
    [InlineData("<link rel=icon href=/favicon.ico>")]
    [InlineData("<link rel=icon href=/only.svg>")]
    [InlineData("<link rel=icon href=/huge.png sizes=1024x1024>")]
    public void Without_a_usable_link_only_favicon_ico_is_tried(string html) => Assert.Equal([_favicon], Candidates(html));

    [Fact]
    public void Favicon_ico_is_asked_at_the_origin_without_user_info_or_query() =>
        Assert.Equal(
            "https://site.test:8443/favicon.ico",
            IconLinks.Favicon(new Uri("https://name:secret@site.test:8443/private/feed?token=abc")).AbsoluteUri);

    private static IEnumerable<string> Candidates(string html)
    {
        var url = new Uri("https://site.test/blog/");
        var page = HtmlLinks.Read(Encoding.UTF8.GetBytes(html), url, 1024, IconLinks.IsIcon);
        return IconLinks.Candidates(page, url).Select(u => u.AbsoluteUri);
    }
}
