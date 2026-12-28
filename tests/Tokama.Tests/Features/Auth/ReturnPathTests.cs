using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.AspNetCore.Routing;
using Tokama.Features.Auth;
using Tokama.Shared.Web;

namespace Tokama.Tests.Features.Auth;

public sealed class ReturnPathTests
{
    private static readonly UrlHelper _url = new(new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()));

    [Theory]
    [InlineData("/x", "/x")]
    [InlineData("/today?a=1", "/today?a=1")]
    [InlineData("//evil.test", null)]
    [InlineData("/\\evil.test", null)]
    [InlineData("https://evil.test", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_a_local_path_is_kept(string? path, string? expected) =>
        Assert.Equal(expected, ReturnPath.Clean(path));

    [Theory]
    [InlineData("/")]
    [InlineData("/x")]
    [InlineData("/x?a=//b")]
    [InlineData("//x")]
    [InlineData("/\\x")]
    [InlineData("/\tx")]
    [InlineData("/x\ny")]
    [InlineData("\\x")]
    [InlineData("x")]
    [InlineData("http://x")]
    [InlineData("javascript:alert(1)")]
    [InlineData("/\u007fx")]
    public void The_rule_agrees_with_the_framework_on_every_path_but_the_tilde_form(string path) =>
        Assert.Equal(_url.IsLocalUrl(path), LocalPath.IsLocal(path));

    [Fact]
    public void A_path_of_200_characters_is_kept_and_201_is_not()
    {
        Assert.NotNull(ReturnPath.Clean("/" + new string('a', 199)));
        Assert.Null(ReturnPath.Clean("/" + new string('a', 200)));
    }
}
