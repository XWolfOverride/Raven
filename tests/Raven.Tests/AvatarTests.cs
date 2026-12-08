using System.IO.Compression;
using System.Numerics;
using Raven.Avatar;

namespace Raven.Tests;

public sealed unsafe class AvatarTests
{
    private static byte[] Render(AvatarModel model, int w, int h, double t = 1.0)
    {
        var anim = new Animator(model);
        anim.Update(t);
        using var r = AvatarRenderers.Create(model, w, h, out _);
        var buf = new byte[w * h * 4];
        fixed (byte* p = buf) r.Render(p);
        return buf;
    }

    [Fact]
    public void El_cuervo_se_dibuja_con_fondo_transparente_y_cuerpo_opaco()
    {
        var buf = Render(Placeholder.Raven(), 180, 260);
        Assert.Equal(0, buf[3]);                                   // esquina: alfa 0
        int opaque = 0;
        for (int i = 3; i < buf.Length; i += 4) if (buf[i] == 255) opaque++;
        Assert.True(opaque > 180 * 260 / 8, $"opacos: {opaque}");
        // premultiplicado: color <= alfa
        for (int i = 0; i < buf.Length; i += 4) Assert.True(buf[i] <= buf[i + 3] && buf[i + 1] <= buf[i + 3] && buf[i + 2] <= buf[i + 3]);
    }

    [Fact]
    public void Cada_pose_cambia_el_dibujo()
    {
        var a = Render(Placeholder.Raven(), 90, 130, 0.0);
        var b = Render(Placeholder.Raven(), 90, 130, 2.3);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Png_de_prueba_se_decodifica()
    {
        var png = MakePng(2, 2, [255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 10, 20, 30, 128]);
        var t = PngDecoder.TryDecode(png)!;
        Assert.Equal(2, t.Width);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 10, 20, 30, 128 }, t.Rgba);
        Assert.Null(PngDecoder.TryDecode([1, 2, 3]));
    }

    [Fact]
    public void Glb_con_un_triangulo_y_una_expresion_vrm1()
    {
        var m = GltfLoader.Load(MakeGlb());
        Assert.Single(m.Nodes);
        Assert.Equal(0, m.Humanoid["head"]);
        Assert.Equal(new MorphBind(0, 0, 1f), m.Expressions["blink"][0]);
        var p = m.Meshes[0].Primitives[0];
        Assert.Equal(3, p.Positions.Length);
        Assert.Equal(new Vector3(1, 0, 0), p.Positions[1]);
        Assert.Equal(new Vector3(0, 0, 1), p.Normals[0]);        // calculada: la cara mira a +Z
        Assert.Single(p.Morphs);
        Assert.Equal(new Vector3(0, 0.5f, 0), p.Morphs[0][2]);
    }

    [Fact]
    public void Guarda_instantanea_si_se_pide()
    {
        var dir = Environment.GetEnvironmentVariable("RAVEN_SNAPSHOT");
        if (string.IsNullOrEmpty(dir)) return;
        var path = Environment.GetEnvironmentVariable("RAVEN_VRM");
        var model = path is { Length: > 0 } ? GltfLoader.Load(path) : Placeholder.Raven();
        var buf = Render(model, 360, 520);
        using var rr = AvatarRenderers.Create(model, 360, 520, out var note);
        var an = new Animator(model);
        var frame = new byte[360 * 520 * 4];
        fixed (byte* fp = frame)
        {
            rr.Render(fp);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 30; i++) { an.Update(i * 0.05); rr.Render(fp); }
            File.WriteAllText(Path.Combine(dir, "ms.txt"), $"{rr.Name}: {sw.ElapsedMilliseconds / 30.0:F1} ms/fotograma {note}");
        }
        File.WriteAllBytes(Path.Combine(dir, "avatar.png"), MakePng(360, 520, Unpremultiply(buf)));
    }

    private static byte[] Unpremultiply(byte[] bgra)
    {
        var o = new byte[bgra.Length];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            // sobre un fondo cuadriculado claro para ver el alfa
            int bg = ((i / 4) % 360 / 20 + (i / 4) / 360 / 20) % 2 == 0 ? 200 : 235;
            o[i] = (byte)Math.Min(255, bgra[i + 2] + bg * (255 - a) / 255);
            o[i + 1] = (byte)Math.Min(255, bgra[i + 1] + bg * (255 - a) / 255);
            o[i + 2] = (byte)Math.Min(255, bgra[i] + bg * (255 - a) / 255);
            o[i + 3] = 255;
        }
        return o;
    }

    // ---- utilidades ----

    private static byte[] MakePng(int w, int h, byte[] rgba)
    {
        using var raw = new MemoryStream();
        using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
            for (int y = 0; y < h; y++) { z.WriteByte(0); z.Write(rgba, y * w * 4, w * 4); }
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(ms, "IHDR", [.. Be(w), .. Be(h), 8, 6, 0, 0, 0]);
        Chunk(ms, "IDAT", raw.ToArray());
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static byte[] Be(int v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

    private static void Chunk(Stream s, string type, byte[] data)
    {
        s.Write(Be(data.Length));
        var td = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        s.Write(td);
        uint crc = 0xFFFFFFFF;
        foreach (var b in td) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1; }
        s.Write(Be((int)~crc));
    }

    private static byte[] MakeGlb()
    {
        // posiciones (3 vértices), morph (desplazamiento) y sin índices ni normales
        var bin = new List<byte>();
        foreach (var f in new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }) bin.AddRange(BitConverter.GetBytes(f));
        foreach (var f in new float[] { 0, 0, 0, 0, 0, 0, 0, 0.5f, 0 }) bin.AddRange(BitConverter.GetBytes(f));
        string json = """
        {"asset":{"version":"2.0"},
         "buffers":[{"byteLength":72}],
         "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":36},{"buffer":0,"byteOffset":36,"byteLength":36}],
         "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3"},{"bufferView":1,"componentType":5126,"count":3,"type":"VEC3"}],
         "meshes":[{"primitives":[{"attributes":{"POSITION":0},"targets":[{"POSITION":1}]}]}],
         "nodes":[{"name":"head","mesh":0}],
         "extensions":{"VRMC_vrm":{"humanoid":{"humanBones":{"head":{"node":0}}},
           "expressions":{"preset":{"blink":{"morphTargetBinds":[{"node":0,"index":0,"weight":1}]}}}}}}
        """;
        var j = System.Text.Encoding.UTF8.GetBytes(json).ToList();
        while (j.Count % 4 != 0) j.Add(0x20);
        var o = new List<byte>();
        o.AddRange(BitConverter.GetBytes(0x46546C67u)); o.AddRange(BitConverter.GetBytes(2u));
        o.AddRange(BitConverter.GetBytes((uint)(12 + 8 + j.Count + 8 + bin.Count)));
        o.AddRange(BitConverter.GetBytes((uint)j.Count)); o.AddRange(BitConverter.GetBytes(0x4E4F534Au)); o.AddRange(j);
        o.AddRange(BitConverter.GetBytes((uint)bin.Count)); o.AddRange(BitConverter.GetBytes(0x004E4942u)); o.AddRange(bin);
        return o.ToArray();
    }
}
