using System.Reflection;
using Tokama.Shared.Versioning;

namespace Tokama.Tests.Shared.Versioning;

public sealed class AppVersionTests
{
    [Theory]
    [InlineData("0.0.0")]
    [InlineData("1.4.2")]
    [InlineData("10.0.99999")]
    public void Three_plain_numbers_are_a_version(string text) =>
        Assert.Equal(text, AppVersion.Parse(text)?.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.5")]
    [InlineData("1.5.0.0")]
    [InlineData("v1.5.0")]
    [InlineData("01.5.0")]
    [InlineData("1.05.0")]
    [InlineData("1.5.00")]
    [InlineData("100000.0.0")]
    [InlineData("1.5.0-rc1")]
    [InlineData("1.5.0+5d874605")]
    [InlineData(" 1.5.0")]
    [InlineData("1.5.0\n")]
    [InlineData("-1.5.0")]
    [InlineData("\u0661.5.0")]
    public void Anything_else_is_not(string? text) => Assert.Null(AppVersion.Parse(text));

    [Theory]
    [InlineData("1.10.0", "1.9.0")]
    [InlineData("1.4.10", "1.4.9")]
    [InlineData("2.0.0", "1.99999.99999")]
    public void Versions_compare_as_numbers(string newer, string older)
    {
        Assert.True(AppVersion.Parse(newer)!.IsNewerThan(AppVersion.Parse(older)!));
        Assert.False(AppVersion.Parse(older)!.IsNewerThan(AppVersion.Parse(newer)!));
        Assert.False(AppVersion.Parse(newer)!.IsNewerThan(AppVersion.Parse(newer)!));
    }

    [Fact]
    public void Only_0_0_0_is_not_a_release()
    {
        Assert.False(AppVersion.Parse("0.0.0")!.IsRelease);
        Assert.True(AppVersion.Parse("0.0.1")!.IsRelease);
    }

    /// <summary>A build without -p:Version, as in development and here, with no commit hash after the number.</summary>
    [Fact]
    public void A_build_that_names_no_version_is_0_0_0()
    {
        var stamp = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();

        Assert.Equal("0.0.0", stamp?.InformationalVersion);
        Assert.False(AppVersion.Running.IsRelease);
    }
}
