using System.Buffers.Binary;
using System.Text;

namespace Tokama.Tests.Features.Icons;

/// <summary>Small picture files, built to the letter of the formats. None is decodable; the check decodes nothing.</summary>
internal static class IconBytes
{
    public static byte[] Png(int width = 32, int height = 32, string? extraChunk = null, byte[]? after = null)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = 8;
        header[9] = 6;
        return
        [
            0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A,
            .. Chunk("IHDR", header),
            .. extraChunk is null ? [] : Chunk(extraChunk, new byte[8]),
            .. Chunk("IDAT", new byte[32]),
            .. Chunk("IEND", []),
            .. after ?? [],
        ];
    }

    /// <summary>Length, name, data and a checksum, which nothing reads.</summary>
    private static byte[] Chunk(string name, byte[] data)
    {
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        Encoding.ASCII.GetBytes(name, chunk.AsSpan(4));
        data.CopyTo(chunk, 8);
        return chunk;
    }

    /// <summary>One entry per picture, all pointing at the same bytes after the directory.</summary>
    public static byte[] Ico(int pictures = 1, uint? length = null, uint? offset = null)
    {
        var directoryEnd = 6 + (16 * pictures);
        var file = new byte[Math.Max(directoryEnd + 64, 80)];
        file[2] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(4), (ushort)pictures);
        for (var i = 0; i < pictures; i++)
        {
            var entry = file.AsSpan(6 + (16 * i));
            BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], length ?? 64);
            BinaryPrimitives.WriteUInt32LittleEndian(entry[12..], offset ?? (uint)directoryEnd);
        }

        return file;
    }

    public static byte[] Jpeg(int width = 32, int height = 32, bool frame = true, bool end = true, int scans = 1, byte[]? after = null)
    {
        List<byte> file = [0xFF, 0xD8, .. Segment(0xE0, new byte[14]), .. Segment(0xDB, new byte[65])];
        if (frame)
        {
            var header = new byte[9];
            header[0] = 8; // precision
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(1), (ushort)height);
            BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(3), (ushort)width);
            header[5] = 1;

            // Progressive when there are several scans.
            file.AddRange(Segment(scans > 1 ? (byte)0xC2 : (byte)0xC0, header));
        }

        for (var i = 0; i < scans; i++)
        {
            file.AddRange(Segment(0xC4, new byte[20]));
            file.AddRange(Segment(0xDA, new byte[6]));
            file.AddRange([0x12, 0x34, 0xFF, 0x00, 0x56]);
        }

        if (end)
        {
            file.AddRange([0xFF, 0xD9]);
        }

        file.AddRange(after ?? []);
        return [.. file];
    }

    private static byte[] Segment(byte marker, byte[] data) =>
        [0xFF, marker, (byte)((data.Length + 2) >> 8), (byte)(data.Length + 2), .. data];
}
