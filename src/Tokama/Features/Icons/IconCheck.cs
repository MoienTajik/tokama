using System.Buffers.Binary;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Icons;

/// <summary>A picture that passed the check, as it is stored and served.</summary>
internal sealed record IconFile(byte[] Content, FeedIconFormat Format);

/// <summary>
/// Whether bytes from a site are a PNG, ICO or JPEG icon. By content only: the address and the site's
/// <c>Content-Type</c> say nothing. Nothing is decoded; what makes the bytes safe to serve is the fixed type and the
/// headers of <see cref="IconEndpoint"/>.
/// </summary>
internal static class IconCheck
{
    public const int MinBytes = 68;
    public const int MaxBytes = 100_000;

    private const int _minSide = 16;
    private const int _maxSide = 512;
    private const int _maxPictures = 20;

    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static ReadOnlySpan<byte> IcoHeader => [0, 0, 1, 0];

    private static ReadOnlySpan<byte> JpegStart => [0xFF, 0xD8, 0xFF];

    private static ReadOnlySpan<byte> JpegEnd => [0xFF, 0xD9];

    public static IconFile? Check(ReadOnlyMemory<byte> body)
    {
        var file = body.Span;
        if (file.Length is < MinBytes or > MaxBytes)
        {
            return null;
        }

        if (file.StartsWith(PngSignature))
        {
            return PngLength(file) is { } length ? new(file[..length].ToArray(), FeedIconFormat.Png) : null;
        }

        if (file.StartsWith(IcoHeader))
        {
            return IsIco(file) ? new(file.ToArray(), FeedIconFormat.Ico) : null;
        }

        if (file.StartsWith(JpegStart))
        {
            return JpegLength(file) is { } length ? new(file[..length].ToArray(), FeedIconFormat.Jpeg) : null;
        }

        return null;
    }

    private static bool IsSide(long side) => side is >= _minSide and <= _maxSide;

    /// <summary>The bytes up to the end of <c>IEND</c>; what follows is cut off. Null when this is no icon.</summary>
    private static int? PngLength(ReadOnlySpan<byte> file)
    {
        // The first chunk: its length, its name, then width and height.
        if (BinaryPrimitives.ReadUInt32BigEndian(file[8..]) != 13 || !file[12..16].SequenceEqual("IHDR"u8)
            || !IsSide(BinaryPrimitives.ReadUInt32BigEndian(file[16..]))
            || !IsSide(BinaryPrimitives.ReadUInt32BigEndian(file[20..])))
        {
            return null;
        }

        // A chunk is its length, its name, the data and a checksum. long: a length is any unsigned 32-bit number.
        long at = PngSignature.Length;
        while (at + 12 <= file.Length)
        {
            var chunk = file[(int)at..];
            var end = at + 12 + BinaryPrimitives.ReadUInt32BigEndian(chunk);
            var name = chunk[4..8];
            if (end > file.Length || name.SequenceEqual("acTL"u8)) // an animation
            {
                return null;
            }

            if (name.SequenceEqual("IEND"u8))
            {
                return (int)end;
            }

            at = end;
        }

        return null;
    }

    private static bool IsIco(ReadOnlySpan<byte> file)
    {
        var pictures = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
        var directoryEnd = 6 + (16 * pictures);
        if (pictures is 0 or > _maxPictures || directoryEnd > file.Length)
        {
            return false;
        }

        for (var i = 0; i < pictures; i++)
        {
            var entry = file.Slice(6 + (16 * i), 16);
            long length = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]);
            if (length == 0 || offset < directoryEnd || offset + length > file.Length)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The bytes up to the last end marker; what follows is cut off. The segments before the first scan are walked, the
    /// scan data is not read. Null when this is no icon.
    /// </summary>
    private static int? JpegLength(ReadOnlySpan<byte> file)
    {
        var frames = 0;
        var at = 2;
        while (at < file.Length && file[at] == 0xFF)
        {
            // A marker is FF and one more byte; further FF bytes before that one are fill.
            while (at < file.Length && file[at] == 0xFF)
            {
                at++;
            }

            if (at + 3 > file.Length)
            {
                return null;
            }

            var marker = file[at++];
            var length = BinaryPrimitives.ReadUInt16BigEndian(file[at..]);
            if (marker is 0x00 or 0xD8 or 0xD9 || length < 2 || at + length > file.Length)
            {
                return null;
            }

            if (marker == 0xDA) // the first scan
            {
                var end = file.LastIndexOf(JpegEnd);
                return frames == 1 && end >= at + length ? end + JpegEnd.Length : null;
            }

            // C0 to CF start a frame, but for C4, C8 and CC: length, precision, height, width.
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (length < 7
                    || !IsSide(BinaryPrimitives.ReadUInt16BigEndian(file[(at + 3)..]))
                    || !IsSide(BinaryPrimitives.ReadUInt16BigEndian(file[(at + 5)..])))
                {
                    return null;
                }

                frames++;
            }

            at += length;
        }

        return null;
    }
}
