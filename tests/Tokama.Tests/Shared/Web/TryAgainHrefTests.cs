using Microsoft.AspNetCore.Http;
using Tokama.Shared.Web;

namespace Tokama.Tests.Shared.Web;

public sealed class TryAgainHrefTests
{
    [Theory]
    [InlineData("/feeds", "?a=1&b=2", "/feeds?a=1&b=2")]
    [InlineData("/a b", null, "/a%20b")]
    [InlineData("//evil.test/x", null, "/")]
    [InlineData("//evil.test/x", "?a=1", "/")]
    [InlineData("/\\evil.test", null, "/%5Cevil.test")]
    [InlineData("/\t/evil.test", null, "/%09/evil.test")]
    [InlineData("", "?a=1", "/")]
    public void Href_is_always_a_path_on_this_site(string path, string? query, string expected) =>
        Assert.Equal(expected, TryAgainHref.Build(new PathString(path), query));
}
