// THROWAWAY (#164, P-B spike). A minimal PNG encoder/decoder so the spike can make and check
// images with known content. NOT production code: P-E (view_canvas) gets its own renderer.
// Delete this folder when the spike's findings have been absorbed (see issue #164).
using System.Buffers.Binary;
using System.IO.Compression;

namespace ToolBox.Host.Tests.ImageSpike;

public static class ThrowawayPng
{
    public static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Strokes reported by the fallback text for <c>flat</c> (square + circle).</summary>
    public const int FlatShapeCount = 2;

    /// <summary>Raw RGB pixels, size*size*3. flat = blue square with a red circle on white; noisy = seeded random.</summary>
    public static byte[] DrawRgb(int size, string content)
    {
        var px = new byte[size * size * 3];
        if (content == "noisy")
        {
            new Random(42).NextBytes(px);
            return px;
        }

        int lo = size / 8, hi = size - size / 8;
        double c = (size - 1) / 2.0, r = size / 4.0;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            (byte R, byte G, byte B) = (255, 255, 255);
            if (x >= lo && x < hi && y >= lo && y < hi) (R, G, B) = (0, 0, 255);
            double dx = x - c, dy = y - c;
            if (dx * dx + dy * dy <= r * r) (R, G, B) = (255, 0, 0);
            int i = (y * size + x) * 3;
            px[i] = R; px[i + 1] = G; px[i + 2] = B;
        }
        return px;
    }

    /// <summary>The agreed text fallback: canvas size + stroke count + dominant colours.</summary>
    public static string Describe(byte[] rgb, int size, string content)
    {
        var counts = new Dictionary<int, int>();
        for (int i = 0; i < rgb.Length; i += 3)
        {
            int key = (rgb[i] << 16) | (rgb[i + 1] << 8) | rgb[i + 2];
            counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        double total = size * (double)size;
        var top = counts.OrderByDescending(kv => kv.Value).Take(3)
            .Select(kv => $"#{kv.Key:x6} {kv.Value / total * 100:0}%");
        int strokes = content == "noisy" ? 0 : FlatShapeCount;
        return $"canvas {size}x{size}, {strokes} strokes, dominant: {string.Join(", ", top)}";
    }

    public static byte[] Encode(byte[] rgb, int size)
    {
        var raw = new byte[size * (size * 3 + 1)];
        for (int y = 0; y < size; y++)
            Buffer.BlockCopy(rgb, y * size * 3, raw, y * (size * 3 + 1) + 1, size * 3); // filter byte 0 = None

        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true))
            zs.Write(raw);

        using var png = new MemoryStream();
        png.Write(Signature);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0), size);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), size);
        ihdr[8] = 8; ihdr[9] = 2; // 8-bit, truecolour RGB
        Chunk(png, "IHDR", ihdr);
        Chunk(png, "IDAT", z.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>Reads width, height and the RGB triple at (x, y). Only understands what <see cref="Encode"/> writes.</summary>
    public static (int Width, int Height, (byte R, byte G, byte B)[] Probes) Decode(byte[] png, params (int X, int Y)[] points)
    {
        int pos = 8, w = 0, h = 0;
        using var idat = new MemoryStream();
        while (pos < png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(pos));
            string type = System.Text.Encoding.ASCII.GetString(png, pos + 4, 4);
            var data = png.AsSpan(pos + 8, len);
            if (type == "IHDR") { w = BinaryPrimitives.ReadInt32BigEndian(data); h = BinaryPrimitives.ReadInt32BigEndian(data[4..]); }
            if (type == "IDAT") idat.Write(data);
            pos += 12 + len;
        }
        idat.Position = 0;
        using var zs = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        zs.CopyTo(raw);
        var bytes = raw.ToArray();
        var probes = points.Select(p =>
        {
            int i = p.Y * (w * 3 + 1) + 1 + p.X * 3;
            return (bytes[i], bytes[i + 1], bytes[i + 2]);
        }).ToArray();
        return (w, h, probes);
    }

    private static void Chunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var td = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type, td);
        data.CopyTo(td, 4);
        s.Write(td);
        BinaryPrimitives.WriteUInt32BigEndian(len, Crc32(td));
        s.Write(len);
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }
}
