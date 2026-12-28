using Tokama.Features.ApiKeys;

namespace Tokama.Tests.Features.ApiKeys;

public sealed class ApiKeyShapeTests
{
    [Theory]
    [InlineData(19, false)]
    [InlineData(20, true)]
    [InlineData(300, true)]
    [InlineData(301, false)]
    public void Length_is_20_to_300(int length, bool ok) =>
        Assert.Equal(ok, ApiKeyShape.Check(new string('k', length)).Ok);

    [Theory]
    [InlineData("sk-ant-0123456789 abcdefghij")]
    [InlineData("sk-ant-0123456789\tabcdefghij")]
    [InlineData("sk-ant-0123456789\nabcdefghij")]
    [InlineData("")]
    [InlineData(null)]
    public void Whitespace_inside_or_nothing_fails(string? raw) => Assert.False(ApiKeyShape.Check(raw).Ok);

    [Fact]
    public void Whitespace_around_the_key_is_trimmed()
    {
        var (ok, trimmed) = ApiKeyShape.Check("  sk-ant-0123456789abcdefghij \r\n");

        Assert.True(ok);
        Assert.Equal("sk-ant-0123456789abcdefghij", trimmed);
    }
}
