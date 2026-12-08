using System.Buffers.Binary;
using System.IO.Compression;

namespace Raven.Avatar;

/// <summary>PNG mínimo (sin entrelazado): todos los tipos de color, 8 y 16 bits y paleta.</summary>
public static class PngDecoder
{
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static Texture? TryDecode(ReadOnlySpan<byte> data)
    {
        if (data.Length < 33 || !data[..8].SequenceEqual(Signature)) return null;
        int w = 0, h = 0, depth = 0, color = 0, interlace = 0;
        byte[]? palette = null, trns = null;
        using var idat = new MemoryStream();
        int p = 8;
        while (p + 12 <= data.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(data[p..]);
            var type = data.Slice(p + 4, 4);
            if (len < 0 || p + 12 + len > data.Length) return null;
            var body = data.Slice(p + 8, len);
            if (type.SequenceEqual("IHDR"u8))
            {
                w = BinaryPrimitives.ReadInt32BigEndian(body);
                h = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                depth = body[8]; color = body[9]; interlace = body[12];
            }
            else if (type.SequenceEqual("PLTE"u8)) palette = body.ToArray();
            else if (type.SequenceEqual("tRNS"u8)) trns = body.ToArray();
            else if (type.SequenceEqual("IDAT"u8)) idat.Write(body);
            else if (type.SequenceEqual("IEND"u8)) break;
            p += 12 + len;
        }
        if (w <= 0 || h <= 0 || interlace != 0 || (depth != 8 && depth != 16 && !(color is 0 or 3))) return null;
        int channels = color switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        if (channels == 0) return null;
        int bitsPerPixel = channels * depth;
        int bpp = Math.Max(1, bitsPerPixel / 8);
        int stride = (w * bitsPerPixel + 7) / 8;

        var raw = new byte[(stride + 1) * h];
        idat.Position = 0;
        try
        {
            using var z = new ZLibStream(idat, CompressionMode.Decompress);
            z.ReadExactly(raw);
        }
        catch (Exception) { return null; }

        var img = new byte[stride * h];
        for (int y = 0; y < h; y++)
        {
            int f = raw[y * (stride + 1)];
            int src = y * (stride + 1) + 1, dst = y * stride, up = dst - stride;
            for (int x = 0; x < stride; x++)
            {
                int a = x >= bpp ? img[dst + x - bpp] : 0;
                int b = y > 0 ? img[up + x] : 0;
                int c = x >= bpp && y > 0 ? img[up + x - bpp] : 0;
                int v = raw[src + x];
                img[dst + x] = (byte)(f switch
                {
                    0 => v,
                    1 => v + a,
                    2 => v + b,
                    3 => v + ((a + b) >> 1),
                    4 => v + Paeth(a, b, c),
                    _ => v,
                });
            }
        }

        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                int s = y * stride;
                byte r, g, b, a = 255;
                switch (color)
                {
                    case 0:
                        r = g = b = Sample(img, s, x, depth, 1);
                        if (trns is { Length: >= 2 } && depth == 8 && img[s + x] == trns[1]) a = 0;
                        break;
                    case 2:
                        r = img[s + (x * 3) * (depth / 8)];
                        g = img[s + (x * 3 + 1) * (depth / 8)];
                        b = img[s + (x * 3 + 2) * (depth / 8)];
                        break;
                    case 3:
                    {
                        int idx = depth == 8 ? img[s + x] : Index(img, s, x, depth);
                        if (palette == null || idx * 3 + 2 >= palette.Length) return null;
                        r = palette[idx * 3]; g = palette[idx * 3 + 1]; b = palette[idx * 3 + 2];
                        if (trns != null && idx < trns.Length) a = trns[idx];
                        break;
                    }
                    case 4:
                        r = g = b = img[s + x * 2 * (depth / 8)];
                        a = img[s + (x * 2 + 1) * (depth / 8)];
                        break;
                    default:
                        r = img[s + x * 4 * (depth / 8)];
                        g = img[s + (x * 4 + 1) * (depth / 8)];
                        b = img[s + (x * 4 + 2) * (depth / 8)];
                        a = img[s + (x * 4 + 3) * (depth / 8)];
                        break;
                }
                rgba[o] = r; rgba[o + 1] = g; rgba[o + 2] = b; rgba[o + 3] = a;
            }
        return new Texture { Width = w, Height = h, Rgba = rgba };
    }

    private static byte Sample(byte[] img, int s, int x, int depth, int _)
    {
        if (depth == 8) return img[s + x];
        if (depth == 16) return img[s + x * 2];
        int v = Index(img, s, x, depth);
        return (byte)(v * 255 / ((1 << depth) - 1));
    }

    private static int Index(byte[] img, int s, int x, int depth)
    {
        int bit = x * depth;
        int shift = 8 - depth - (bit & 7);
        return (img[s + (bit >> 3)] >> shift) & ((1 << depth) - 1);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }
}
