namespace Raven.Avatar;

/// <summary>
/// JPEG base (secuencial, Huffman, 8 bits) con cualquier muestreo de croma y reinicios.
/// Sin progresivo, aritmético ni CMYK: en esos casos devuelve null y el material usa solo su color.
/// </summary>
public static class JpegDecoder
{
    private static readonly int[] Zigzag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    private sealed class Huff
    {
        public readonly int[] MaxCode = new int[18];
        public readonly int[] ValPtr = new int[17];
        public readonly int[] MinCode = new int[17];
        public byte[] Values = [];

        public Huff(ReadOnlySpan<byte> counts, byte[] values)
        {
            Values = values;
            int code = 0, k = 0;
            for (int l = 1; l <= 16; l++)
            {
                ValPtr[l] = k;
                MinCode[l] = code;
                code += counts[l - 1];
                k += counts[l - 1];
                MaxCode[l] = counts[l - 1] == 0 ? -1 : code - 1;
                code <<= 1;
            }
            MaxCode[17] = int.MaxValue;
        }
    }

    private sealed class Comp
    {
        public int Id, H, V, Tq, Td, Ta, Pred;
        public int BlocksW, BlocksH;
        public byte[] Plane = [];       // BlocksW*8 × BlocksH*8
    }

    private sealed class Bits(byte[] d, int pos)
    {
        public int Pos = pos;
        private int _acc, _n;
        public bool Marker;             // se topó con un marcador

        public int Bit()
        {
            if (_n == 0)
            {
                if (Pos >= d.Length) { Marker = true; return 0; }
                int b = d[Pos++];
                if (b == 0xFF)
                {
                    int b2 = Pos < d.Length ? d[Pos] : 0;
                    if (b2 == 0) Pos++;
                    else { Pos--; Marker = true; return 0; }
                }
                _acc = b; _n = 8;
            }
            _n--;
            return (_acc >> _n) & 1;
        }

        public int Receive(int n) { int v = 0; for (int i = 0; i < n; i++) v = (v << 1) | Bit(); return v; }
        public void Reset() { _n = 0; Marker = false; }
    }

    private static int Decode(Bits b, Huff h)
    {
        int code = 0;
        for (int l = 1; l <= 16; l++)
        {
            code = (code << 1) | b.Bit();
            if (h.MaxCode[l] >= 0 && code <= h.MaxCode[l] && code >= h.MinCode[l])
                return h.Values[h.ValPtr[l] + code - h.MinCode[l]];
            if (b.Marker) return 0;
        }
        return 0;
    }

    private static int Extend(int v, int t) => t == 0 ? 0 : v < (1 << (t - 1)) ? v - (1 << t) + 1 : v;

    private static readonly float[] Cos = BuildCos();
    private static float[] BuildCos()
    {
        var c = new float[64];
        for (int x = 0; x < 8; x++)
            for (int u = 0; u < 8; u++)
                c[x * 8 + u] = (float)((u == 0 ? 1 / Math.Sqrt(2) : 1) * Math.Cos((2 * x + 1) * u * Math.PI / 16) / 2);
        return c;
    }

    public static Texture? TryDecode(ReadOnlySpan<byte> span)
    {
        if (span.Length < 4 || span[0] != 0xFF || span[1] != 0xD8) return null;
        var d = span.ToArray();
        try { return Decode(d); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or InvalidDataException) { return null; }
    }

    private static Texture? Decode(byte[] d)
    {
        var qt = new int[4][];
        var dc = new Huff?[4];
        var ac = new Huff?[4];
        Comp[] comps = [];
        int width = 0, height = 0, restart = 0, hmax = 1, vmax = 1;
        int p = 2;
        while (p + 4 <= d.Length)
        {
            if (d[p] != 0xFF) { p++; continue; }
            int m = d[p + 1];
            if (m == 0xFF) { p++; continue; }
            if (m == 0xD8 || (m >= 0xD0 && m <= 0xD7) || m == 0x01) { p += 2; continue; }
            if (m == 0xD9) break;
            int len = (d[p + 2] << 8) | d[p + 3];
            int s = p + 4, e = p + 2 + len;
            switch (m)
            {
                case 0xDB:
                    while (s < e)
                    {
                        int pq = d[s] >> 4, tq = d[s] & 15; s++;
                        var t = new int[64];
                        for (int i = 0; i < 64; i++) { t[Zigzag[i]] = pq == 0 ? d[s++] : (d[s++] << 8) | d[s++]; }
                        if (tq < 4) qt[tq] = t;
                    }
                    break;
                case 0xC4:
                    while (s < e)
                    {
                        int tc = d[s] >> 4, th = d[s] & 15; s++;
                        var counts = d.AsSpan(s, 16).ToArray(); s += 16;
                        int total = counts.Sum(x => (int)x);
                        var vals = d.AsSpan(s, total).ToArray(); s += total;
                        var h = new Huff(counts, vals);
                        if (th < 4) { if (tc == 0) dc[th] = h; else ac[th] = h; }
                    }
                    break;
                case 0xC0:
                case 0xC1:
                {
                    if (d[s] != 8) return null;
                    height = (d[s + 1] << 8) | d[s + 2]; width = (d[s + 3] << 8) | d[s + 4];
                    int n = d[s + 5];
                    if (n != 1 && n != 3) return null;
                    comps = new Comp[n];
                    for (int i = 0; i < n; i++)
                    {
                        comps[i] = new Comp { Id = d[s + 6 + i * 3], H = d[s + 7 + i * 3] >> 4, V = d[s + 7 + i * 3] & 15, Tq = d[s + 8 + i * 3] };
                        if (comps[i].H is < 1 or > 4 || comps[i].V is < 1 or > 4) return null;
                        hmax = Math.Max(hmax, comps[i].H); vmax = Math.Max(vmax, comps[i].V);
                    }
                    break;
                }
                case 0xC2: case 0xC3: case 0xC5: case 0xC6: case 0xC7: case 0xC9: case 0xCA: case 0xCB: case 0xCD: case 0xCE: case 0xCF:
                    return null;                       // progresivo, sin pérdida o aritmético
                case 0xDD: restart = (d[s] << 8) | d[s + 1]; break;
                case 0xDA:
                {
                    if (comps.Length == 0 || width <= 0 || height <= 0) return null;
                    int ns = d[s++];
                    var order = new Comp[ns];
                    for (int i = 0; i < ns; i++)
                    {
                        int id = d[s++], tt = d[s++];
                        order[i] = comps.First(c => c.Id == id);
                        order[i].Td = tt >> 4; order[i].Ta = tt & 15;
                    }
                    int mcuW = 8 * hmax, mcuH = 8 * vmax;
                    int mcusX = (width + mcuW - 1) / mcuW, mcusY = (height + mcuH - 1) / mcuH;
                    foreach (var c in comps)
                    {
                        c.BlocksW = mcusX * c.H; c.BlocksH = mcusY * c.V;
                        c.Plane = new byte[c.BlocksW * 8 * c.BlocksH * 8];
                        if (qt[c.Tq] == null) return null;
                    }
                    var bits = new Bits(d, e);
                    var block = new int[64];
                    var tmp = new float[64];
                    int mcu = 0, total = mcusX * mcusY;
                    foreach (var c in comps) c.Pred = 0;
                    for (int my = 0; my < mcusY; my++)
                        for (int mx = 0; mx < mcusX; mx++, mcu++)
                        {
                            if (restart > 0 && mcu > 0 && mcu % restart == 0)
                            {
                                bits.Reset();
                                // saltar hasta el marcador RSTn
                                while (bits.Pos + 1 < d.Length && !(d[bits.Pos] == 0xFF && d[bits.Pos + 1] >= 0xD0 && d[bits.Pos + 1] <= 0xD7)) bits.Pos++;
                                bits.Pos += 2;
                                foreach (var c in comps) c.Pred = 0;
                            }
                            foreach (var c in order)
                                for (int by = 0; by < c.V; by++)
                                    for (int bx = 0; bx < c.H; bx++)
                                    {
                                        Array.Clear(block);
                                        int t = Decode(bits, dc[c.Td] ?? throw new InvalidDataException());
                                        c.Pred += Extend(bits.Receive(t), t);
                                        var q = qt[c.Tq];
                                        block[0] = c.Pred * q[0];
                                        for (int k = 1; k < 64;)
                                        {
                                            int rs = Decode(bits, ac[c.Ta] ?? throw new InvalidDataException());
                                            int r = rs >> 4, sz = rs & 15;
                                            if (sz == 0) { if (r == 15) { k += 16; continue; } break; }
                                            k += r;
                                            if (k > 63) break;
                                            block[Zigzag[k]] = Extend(bits.Receive(sz), sz) * q[Zigzag[k]];
                                            k++;
                                        }
                                        Idct(block, tmp, c.Plane, c.BlocksW * 8, (mx * c.H + bx) * 8, (my * c.V + by) * 8);
                                    }
                        }
                    _ = total;
                    return ToTexture(comps, width, height, hmax, vmax);
                }
            }
            p = e;
        }
        return null;
    }

    private static void Idct(int[] blk, float[] tmp, byte[] plane, int stride, int ox, int oy)
    {
        for (int y = 0; y < 8; y++)           // filas
            for (int x = 0; x < 8; x++)
            {
                float s = 0;
                for (int u = 0; u < 8; u++) s += Cos[x * 8 + u] * blk[y * 8 + u];
                tmp[y * 8 + x] = s;
            }
        for (int x = 0; x < 8; x++)           // columnas
            for (int y = 0; y < 8; y++)
            {
                float s = 0;
                for (int v = 0; v < 8; v++) s += Cos[y * 8 + v] * tmp[v * 8 + x];
                int val = (int)MathF.Round(s + 128f);
                plane[(oy + y) * stride + ox + x] = (byte)(val < 0 ? 0 : val > 255 ? 255 : val);
            }
    }

    private static Texture ToTexture(Comp[] comps, int w, int h, int hmax, int vmax)
    {
        var rgba = new byte[w * h * 4];
        var c0 = comps[0];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                float Y = Sample(c0, x, y, hmax, vmax);
                if (comps.Length == 1) { rgba[o] = rgba[o + 1] = rgba[o + 2] = (byte)Y; }
                else
                {
                    float cb = Sample(comps[1], x, y, hmax, vmax) - 128f, cr = Sample(comps[2], x, y, hmax, vmax) - 128f;
                    rgba[o] = Clamp(Y + 1.402f * cr);
                    rgba[o + 1] = Clamp(Y - 0.344136f * cb - 0.714136f * cr);
                    rgba[o + 2] = Clamp(Y + 1.772f * cb);
                }
                rgba[o + 3] = 255;
            }
        return new Texture { Width = w, Height = h, Rgba = rgba };
    }

    private static float Sample(Comp c, int x, int y, int hmax, int vmax) =>
        c.Plane[(y * c.V / vmax) * (c.BlocksW * 8) + x * c.H / hmax];

    private static byte Clamp(float v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5f));
}
