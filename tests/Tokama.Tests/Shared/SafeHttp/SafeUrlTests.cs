using Tokama.Shared.SafeHttp;

namespace Tokama.Tests.Shared.SafeHttp;

public sealed class SafeUrlTests
{
    [Theory]
    [InlineData("https://a.example/", true)]
    [InlineData("http://a.example/feed?x=1", true)]
    [InlineData("http://127.0.0.1/", false)]
    [InlineData("http://10.0.0.1/", false)]
    [InlineData("http://[::1]/", false)]
    [InlineData("http://postgres/", false)]
    [InlineData("http://db.internal/", false)]
    [InlineData("https://a.example:8443/", false)]
    [InlineData("https://u:p@a.example/", false)]
    [InlineData("ftp://a.example/", false)]
    public void Only_an_address_SafeHttp_would_not_refuse_is_fetchable(string url, bool expected) =>
        Assert.Equal(expected, SafeUrl.IsFetchable(new Uri(url)));
}
