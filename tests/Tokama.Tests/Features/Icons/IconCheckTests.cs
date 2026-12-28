using System.Buffers.Binary;
using System.Text;
using Tokama.Features.Icons;
using Tokama.Shared.Data.Entities;

namespace Tokama.Tests.Features.Icons;

public sealed class IconCheckTests
{
    private static readonly Dictionary<string, (byte[] File, FeedIconFormat? Expected)> _cases = new(StringComparer.Ordinal)
    {
        ["png"] = (IconBytes.Png(), FeedIconFormat.Png),
        ["png 16 by 512"] = (IconBytes.Png(16, 512), FeedIconFormat.Png),
        ["png 8 by 8"] = (IconBytes.Png(8, 8), null),
        ["png too low"] = (IconBytes.Png(32, 15), null),
        ["png 2000 by 2000"] = (IconBytes.Png(2000, 2000), null),
        ["animated png"] = (IconBytes.Png(extraChunk: "acTL"), null),
        ["png chunk past the end"] = (PngWithChunkLength(200), null),
        ["png chunk length near 2^32"] = (PngWithChunkLength(uint.MaxValue - 7), null),
        ["png without IEND"] = (IconBytes.Png()[..^12], null),
        ["ico"] = (IconBytes.Ico(), FeedIconFormat.Ico),
        ["ico of 20 pictures"] = (IconBytes.Ico(20), FeedIconFormat.Ico),
        ["ico of 21 pictures"] = (IconBytes.Ico(21), null),
        ["ico of no picture"] = (IconBytes.Ico(0), null),
        ["ico entry past the end"] = (IconBytes.Ico(length: 1000), null),
        ["ico entry near 2^32"] = (IconBytes.Ico(length: uint.MaxValue, offset: uint.MaxValue), null),
        ["ico entry inside the directory"] = (IconBytes.Ico(offset: 6), null),
        ["ico entry of no length"] = (IconBytes.Ico(length: 0), null),
        ["jpeg"] = (IconBytes.Jpeg(), FeedIconFormat.Jpeg),
        ["progressive jpeg"] = (IconBytes.Jpeg(scans: 3), FeedIconFormat.Jpeg),
        ["jpeg without a frame header"] = (IconBytes.Jpeg(frame: false), null),
        ["jpeg 8 by 8"] = (IconBytes.Jpeg(8, 8), null),
        ["jpeg 2000 by 2000"] = (IconBytes.Jpeg(2000, 2000), null),
        ["jpeg segment past the end"] = ([0xFF, 0xD8, 0xFF, 0xE0, 0xFF, 0x00, .. new byte[100]], null),
        ["jpeg without an end"] = (IconBytes.Jpeg(end: false), null),
        ["a jpeg start and then a page"] = ([0xFF, 0xD8, 0xFF, .. Text("<!doctype html><title>no</title><script>alert(1)</script>"), .. new byte[40]], null),
        ["svg"] = (Text("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 32 32\"><rect width=\"32\" height=\"32\"/></svg>"), null),
        ["a page"] = (Text("<!doctype html><html><head><title>Not found</title></head><body>404</body></html>"), null),
        ["gif"] = ([.. Text("GIF89a"), .. new byte[80]], null),
        ["100,000 bytes"] = (Filled(100_000), FeedIconFormat.Ico),
        ["100,001 bytes"] = (Filled(100_001), null),
        ["67 bytes"] = (IconBytes.Ico()[..67], null),
    };

    public static TheoryData<string> Cases => new(_cases.Keys);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Only_a_small_still_png_ico_or_jpeg_is_an_icon(string name)
    {
        var (file, expected) = _cases[name];

        Assert.Equal(expected, IconCheck.Check(file)?.Format);
    }

    [Fact]
    public void What_follows_the_end_of_a_png_or_jpeg_is_cut_off()
    {
        var hidden = Text("<script>alert(1)</script>");

        Assert.Equal(IconBytes.Png(), IconCheck.Check(IconBytes.Png(after: hidden))!.Content);
        Assert.Equal(IconBytes.Jpeg(), IconCheck.Check(IconBytes.Jpeg(after: hidden))!.Content);
        Assert.Equal(IconBytes.Ico(), IconCheck.Check(IconBytes.Ico())!.Content);
    }

    private static byte[] Text(string text) => Encoding.ASCII.GetBytes(text);

    private static byte[] Filled(int length)
    {
        var file = new byte[length];
        IconBytes.Ico().CopyTo(file, 0);
        return file;
    }

    // The length of the chunk after IHDR.
    private static byte[] PngWithChunkLength(uint length)
    {
        var file = IconBytes.Png();
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(33), length);
        return file;
    }
}
