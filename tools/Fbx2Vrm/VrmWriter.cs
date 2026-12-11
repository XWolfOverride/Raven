using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using System.Text.Json;

namespace Fbx2Vrm;

/// <summary>Escribe un .vrm (GLB con la extensión VRMC_vrm 1.0) a partir del modelo leído.</summary>
public static class VrmWriter
{
    private sealed class Buf
    {
        public readonly MemoryStream Data = new();
        public readonly List<(int Offset, int Length, int Target)> Views = [];
        public int View(ReadOnlySpan<byte> bytes, int target = 0)
        {
            while (Data.Length % 4 != 0) Data.WriteByte(0);
            Views.Add(((int)Data.Length, bytes.Length, target));
            Data.Write(bytes);
            return Views.Count - 1;
        }
    }

    private sealed record Acc(int View, int ComponentType, int Count, string Type, float[]? Min, float[]? Max);

    private static readonly Dictionary<string, string[]> PresetShapes = new(StringComparer.Ordinal)
    {
        ["aa"] = ["v_aa"], ["ih"] = ["v_ih"], ["ou"] = ["v_ou"], ["ee"] = ["v_ee"], ["oh"] = ["v_oh"],
        ["blink"] = ["e_(Blink)"],
        ["happy"] = ["m_ :)"], ["sad"] = ["m_ :(", "eb_(Worried)"], ["angry"] = ["eb_(Anger)", "ex_(Pissed)"],
        ["surprised"] = ["eb_(Surprise)"], ["relaxed"] = ["e_(Squint)"],
    };

    public static byte[] Write(Model model, Options opt)
    {
        var buf = new Buf();
        var accs = new List<Acc>();
        int AddAcc(ReadOnlySpan<byte> bytes, int ct, int count, string type, int target = 0, float[]? min = null, float[]? max = null)
        {
            accs.Add(new Acc(buf.View(bytes, target), ct, count, type, min, max));
            return accs.Count - 1;
        }
        var sparseAccs = new List<(int Count, int IndView, int ValView, int ValCount, float[] Min, float[] Max)>();

        // ---- nodos: huesos conservados, luego una por malla
        var kept = model.Bones.Where(b => b.Keep).ToList();
        for (int i = 0; i < kept.Count; i++) { kept[i].Node = i; kept[i].Joint = i; }
        int meshNodeBase = kept.Count;

        // ---- imágenes y materiales
        var imageOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var images = new List<(int View, string Mime)>();
        foreach (var mat in model.Materials)
            if (mat.TextureFile is { } tf && Path.GetExtension(tf).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" && !imageOf.ContainsKey(tf))
            {
                var bytes = File.ReadAllBytes(tf);
                imageOf[tf] = images.Count;
                images.Add((buf.View(bytes), Path.GetExtension(tf).Equals(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg"));
                if (bytes.Length > 26 && bytes[1] == 'P' && bytes[25] is 4 or 6 && !opt.Mask.Contains(mat.Name)) mat.Alpha = "BLEND";
            }
        foreach (var mat in model.Materials)
        {
            if (opt.Blend.Contains(mat.Name)) mat.Alpha = "BLEND";
            else if (opt.Mask.Contains(mat.Name)) mat.Alpha = "MASK";
            else if (mat.TextureFile is { } t && imageOf.TryGetValue(t, out var ii) && images[ii].Mime == "image/png" && IsAlphaPng(t) && !opt.Mask.Contains(mat.Name)) mat.Alpha = "BLEND";
        }

        // ---- mallas
        var meshJson = new List<byte[]>();
        for (int mi = 0; mi < model.Meshes.Count; mi++)
        {
            var me = model.Meshes[mi];
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("name", me.Name);
                w.WriteStartArray("primitives");
                foreach (var p in me.Prims)
                {
                    w.WriteStartObject();
                    w.WriteStartObject("attributes");
                    var pmin = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
                    var pmax = new float[] { float.MinValue, float.MinValue, float.MinValue };
                    foreach (var v in p.Pos) { pmin[0] = MathF.Min(pmin[0], v.X); pmin[1] = MathF.Min(pmin[1], v.Y); pmin[2] = MathF.Min(pmin[2], v.Z); pmax[0] = MathF.Max(pmax[0], v.X); pmax[1] = MathF.Max(pmax[1], v.Y); pmax[2] = MathF.Max(pmax[2], v.Z); }
                    w.WriteNumber("POSITION", AddAcc(Bytes(p.Pos), 5126, p.Pos.Length, "VEC3", 34962, pmin, pmax));
                    w.WriteNumber("NORMAL", AddAcc(Bytes(p.Nrm), 5126, p.Nrm.Length, "VEC3", 34962));
                    w.WriteNumber("TEXCOORD_0", AddAcc(Bytes(p.Uv), 5126, p.Uv.Length, "VEC2", 34962));
                    var joints = new ushort[p.Joints.Length];
                    for (int i = 0; i < joints.Length; i++) joints[i] = p.Weights[i] > 0 ? (ushort)model.Bones[p.Joints[i]].Joint : (ushort)0;
                    w.WriteNumber("JOINTS_0", AddAcc(Bytes(joints), 5123, joints.Length / 4, "VEC4", 34962));
                    w.WriteNumber("WEIGHTS_0", AddAcc(Bytes(p.Weights), 5126, p.Weights.Length / 4, "VEC4", 34962));
                    w.WriteEndObject();
                    w.WriteNumber("indices", AddAcc(Bytes(p.Indices), 5125, p.Indices.Length, "SCALAR", 34963));
                    w.WriteNumber("material", p.Material);
                    if (p.Morphs.Length > 0)
                    {
                        w.WriteStartArray("targets");
                        foreach (var t in p.Morphs)
                        {
                            w.WriteStartObject();
                            var tmin = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
                            var tmax = new float[] { float.MinValue, float.MinValue, float.MinValue };
                            foreach (var v in t) { tmin[0] = MathF.Min(tmin[0], v.X); tmin[1] = MathF.Min(tmin[1], v.Y); tmin[2] = MathF.Min(tmin[2], v.Z); tmax[0] = MathF.Max(tmax[0], v.X); tmax[1] = MathF.Max(tmax[1], v.Y); tmax[2] = MathF.Max(tmax[2], v.Z); }
                            w.WriteNumber("POSITION", AddAcc(Bytes(t), 5126, t.Length, "VEC3", 34962, tmin, tmax));
                            w.WriteEndObject();
                        }
                        w.WriteEndArray();
                    }
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                if (me.Shapes.Count > 0)
                {
                    w.WriteStartObject("extras");
                    w.WriteStartArray("targetNames");
                    foreach (var s in me.Shapes) w.WriteStringValue(s);
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            meshJson.Add(ms.ToArray());
        }
        _ = sparseAccs;

        // ---- piel
        var ibm = new List<Matrix4x4>();
        foreach (var b in kept) { Matrix4x4.Invert(b.World, out var inv); ibm.Add(inv); }
        int ibmAcc = AddAcc(MatBytes(ibm), 5126, ibm.Count, "MAT4");

        // ---- JSON final
        using var js = new MemoryStream();
        using (var w = new Utf8JsonWriter(js))
        {
            w.WriteStartObject();
            w.WriteStartObject("asset"); w.WriteString("version", "2.0"); w.WriteString("generator", "fbx2vrm (Raven)"); w.WriteEndObject();
            w.WriteStartArray("extensionsUsed"); w.WriteStringValue("VRMC_vrm"); w.WriteEndArray();
            w.WriteNumber("scene", 0);
            w.WriteStartArray("scenes");
            w.WriteStartObject(); w.WriteStartArray("nodes");
            foreach (var b in kept.Where(b => b.Parent == null || !b.Parent.Keep)) w.WriteNumberValue(b.Node);
            for (int i = 0; i < model.Meshes.Count; i++) w.WriteNumberValue(meshNodeBase + i);
            w.WriteEndArray(); w.WriteEndObject(); w.WriteEndArray();

            w.WriteStartArray("nodes");
            foreach (var b in kept)
            {
                w.WriteStartObject();
                w.WriteString("name", b.Name);
                var local = b.World;
                if (b.Parent is { Keep: true } kp) { Matrix4x4.Invert(kp.World, out var pinv); local = b.World * pinv; }
                if (Matrix4x4.Decompose(local, out var s, out var r, out var t))
                {
                    w.WriteStartArray("translation"); w.WriteNumberValue(t.X); w.WriteNumberValue(t.Y); w.WriteNumberValue(t.Z); w.WriteEndArray();
                    w.WriteStartArray("rotation"); w.WriteNumberValue(r.X); w.WriteNumberValue(r.Y); w.WriteNumberValue(r.Z); w.WriteNumberValue(r.W); w.WriteEndArray();
                    if (MathF.Abs(s.X - 1) > 1e-4f || MathF.Abs(s.Y - 1) > 1e-4f || MathF.Abs(s.Z - 1) > 1e-4f)
                    { w.WriteStartArray("scale"); w.WriteNumberValue(s.X); w.WriteNumberValue(s.Y); w.WriteNumberValue(s.Z); w.WriteEndArray(); }
                }
                var kids = kept.Where(c => c.Parent == b).ToList();
                if (kids.Count > 0) { w.WriteStartArray("children"); foreach (var c in kids) w.WriteNumberValue(c.Node); w.WriteEndArray(); }
                w.WriteEndObject();
            }
            for (int i = 0; i < model.Meshes.Count; i++)
            {
                w.WriteStartObject(); w.WriteString("name", model.Meshes[i].Name); w.WriteNumber("mesh", i); w.WriteNumber("skin", 0); w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("skins");
            w.WriteStartObject();
            w.WriteNumber("inverseBindMatrices", ibmAcc);
            w.WriteStartArray("joints"); foreach (var b in kept) w.WriteNumberValue(b.Node); w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();

            w.WriteStartArray("meshes"); foreach (var m in meshJson) w.WriteRawValue(m); w.WriteEndArray();

            w.WriteStartArray("materials");
            foreach (var mat in model.Materials)
            {
                w.WriteStartObject();
                w.WriteString("name", mat.Name);
                w.WriteStartObject("pbrMetallicRoughness");
                w.WriteStartArray("baseColorFactor"); w.WriteNumberValue(mat.Color.X); w.WriteNumberValue(mat.Color.Y); w.WriteNumberValue(mat.Color.Z); w.WriteNumberValue(1f); w.WriteEndArray();
                if (mat.TextureFile is { } tf && imageOf.TryGetValue(tf, out var ii))
                { w.WriteStartObject("baseColorTexture"); w.WriteNumber("index", ii); w.WriteEndObject(); }
                w.WriteNumber("metallicFactor", 0); w.WriteNumber("roughnessFactor", 1);
                w.WriteEndObject();
                w.WriteString("alphaMode", mat.Alpha);
                if (mat.Alpha == "MASK") w.WriteNumber("alphaCutoff", 0.5);
                w.WriteBoolean("doubleSided", mat.DoubleSided);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            if (images.Count > 0)
            {
                w.WriteStartArray("samplers");
                w.WriteStartObject(); w.WriteNumber("magFilter", 9729); w.WriteNumber("minFilter", 9987); w.WriteNumber("wrapS", 10497); w.WriteNumber("wrapT", 10497); w.WriteEndObject();
                w.WriteEndArray();
                w.WriteStartArray("textures");
                for (int i = 0; i < images.Count; i++) { w.WriteStartObject(); w.WriteNumber("source", i); w.WriteNumber("sampler", 0); w.WriteEndObject(); }
                w.WriteEndArray();
                w.WriteStartArray("images");
                foreach (var im in images) { w.WriteStartObject(); w.WriteNumber("bufferView", im.View); w.WriteString("mimeType", im.Mime); w.WriteEndObject(); }
                w.WriteEndArray();
            }

            w.WriteStartArray("accessors");
            foreach (var a in accs)
            {
                w.WriteStartObject();
                w.WriteNumber("bufferView", a.View); w.WriteNumber("componentType", a.ComponentType); w.WriteNumber("count", a.Count); w.WriteString("type", a.Type);
                if (a.Min != null) { w.WriteStartArray("min"); foreach (var f in a.Min) w.WriteNumberValue(f); w.WriteEndArray(); }
                if (a.Max != null) { w.WriteStartArray("max"); foreach (var f in a.Max) w.WriteNumberValue(f); w.WriteEndArray(); }
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("bufferViews");
            foreach (var (off, len, target) in buf.Views)
            {
                w.WriteStartObject(); w.WriteNumber("buffer", 0); w.WriteNumber("byteOffset", off); w.WriteNumber("byteLength", len);
                if (target != 0) w.WriteNumber("target", target);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("buffers"); w.WriteStartObject(); w.WriteNumber("byteLength", (int)buf.Data.Length); w.WriteEndObject(); w.WriteEndArray();

            WriteVrm(w, model, opt, kept, meshNodeBase);
            w.WriteEndObject();
        }

        var json = js.ToArray();
        var bin = buf.Data.ToArray();
        int jl = (json.Length + 3) & ~3, bl = (bin.Length + 3) & ~3;
        var glb = new byte[12 + 8 + jl + 8 + bl];
        BinaryPrimitives.WriteUInt32LittleEndian(glb, 0x46546C67);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(4), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(8), (uint)glb.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(12), (uint)jl);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(16), 0x4E4F534A);
        json.CopyTo(glb, 20);
        for (int i = json.Length; i < jl; i++) glb[20 + i] = 0x20;
        int bo = 20 + jl;
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(bo), (uint)bl);
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(bo + 4), 0x004E4942);
        bin.CopyTo(glb, bo + 8);
        return glb;
    }

    private static bool IsAlphaPng(string path)
    {
        using var f = File.OpenRead(path);
        var h = new byte[26];
        return f.Read(h, 0, 26) == 26 && h[1] == 'P' && h[25] is 4 or 6;
    }

    private static void WriteVrm(Utf8JsonWriter w, Model model, Options opt, List<Bone> kept, int meshNodeBase)
    {
        w.WriteStartObject("extensions");
        w.WriteStartObject("VRMC_vrm");
        w.WriteString("specVersion", "1.0");
        w.WriteStartObject("meta");
        w.WriteString("name", opt.Title.Length > 0 ? opt.Title : Path.GetFileNameWithoutExtension(opt.Input));
        w.WriteStartArray("authors"); w.WriteStringValue(opt.Author.Length > 0 ? opt.Author : "unknown"); w.WriteEndArray();
        w.WriteString("licenseUrl", "https://vrm.dev/licenses/1.0/");
        w.WriteString("avatarPermission", "onlyAuthor");
        w.WriteString("commercialUsage", "personalNonProfit");
        w.WriteBoolean("allowRedistribution", false);
        w.WriteString("modification", "prohibited");
        w.WriteEndObject();

        w.WriteStartObject("humanoid");
        w.WriteStartObject("humanBones");
        var seen = new HashSet<string>();
        foreach (var b in kept)
            if (Humanoid.Map(b.Name) is { } hn && seen.Add(hn))
            { w.WriteStartObject(hn); w.WriteNumber("node", b.Node); w.WriteEndObject(); }
        w.WriteEndObject();
        w.WriteEndObject();

        // expresiones: presets conocidos + todas las formas como personalizadas
        var shapeNames = model.Meshes.SelectMany(m => m.Shapes).Distinct().ToList();
        void WriteBinds(string shape)
        {
            w.WriteStartArray("morphTargetBinds");
            for (int mi = 0; mi < model.Meshes.Count; mi++)
            {
                int idx = model.Meshes[mi].Shapes.IndexOf(shape);
                if (idx < 0) continue;
                w.WriteStartObject(); w.WriteNumber("node", meshNodeBase + mi); w.WriteNumber("index", idx); w.WriteNumber("weight", 1.0); w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        w.WriteStartObject("expressions");
        w.WriteStartObject("preset");
        foreach (var (preset, list) in PresetShapes)
        {
            var have = list.Where(shapeNames.Contains).ToList();
            if (have.Count == 0) continue;
            w.WriteStartObject(preset);
            w.WriteStartArray("morphTargetBinds");
            foreach (var shape in have)
                for (int mi = 0; mi < model.Meshes.Count; mi++)
                {
                    int idx = model.Meshes[mi].Shapes.IndexOf(shape);
                    if (idx < 0) continue;
                    w.WriteStartObject(); w.WriteNumber("node", meshNodeBase + mi); w.WriteNumber("index", idx); w.WriteNumber("weight", 1.0); w.WriteEndObject();
                }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndObject();
        w.WriteStartObject("custom");
        foreach (var s in shapeNames)
        {
            w.WriteStartObject(Sanitize(s));
            WriteBinds(s);
            w.WriteEndObject();
        }
        w.WriteEndObject();
        w.WriteEndObject();

        w.WriteEndObject();   // VRMC_vrm
        w.WriteEndObject();   // extensions
    }

    private static string Sanitize(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s) sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        return sb.ToString().Trim('_');
    }

    private static byte[] Bytes(Vector3[] a) { var r = new byte[a.Length * 12]; for (int i = 0; i < a.Length; i++) { BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(i * 12), a[i].X); BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(i * 12 + 4), a[i].Y); BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(i * 12 + 8), a[i].Z); } return r; }
    private static byte[] Bytes(Vector2[] a) { var r = new byte[a.Length * 8]; for (int i = 0; i < a.Length; i++) { BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(i * 8), a[i].X); BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(i * 8 + 4), a[i].Y); } return r; }
    private static byte[] Bytes(float[] a) { var r = new byte[a.Length * 4]; for (int i = 0; i < a.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(i * 4), a[i]); return r; }
    private static byte[] Bytes(ushort[] a) { var r = new byte[a.Length * 2]; for (int i = 0; i < a.Length; i++) BinaryPrimitives.WriteUInt16LittleEndian(r.AsSpan(i * 2), a[i]); return r; }
    private static byte[] Bytes(int[] a) { var r = new byte[a.Length * 4]; for (int i = 0; i < a.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(i * 4), (uint)a[i]); return r; }
    private static byte[] MatBytes(List<Matrix4x4> l)
    {
        var r = new byte[l.Count * 64];
        for (int i = 0; i < l.Count; i++)
        {
            var m = l[i]; float[] f = [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];
            for (int k = 0; k < 16; k++) BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(i * 64 + k * 4), f[k]);
        }
        return r;
    }
}
