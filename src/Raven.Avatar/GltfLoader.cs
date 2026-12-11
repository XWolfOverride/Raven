using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;

namespace Raven.Avatar;

/// <summary>Lee .vrm / .glb (glTF 2.0 binario) con humanoide y expresiones de VRM 0.x y 1.0.</summary>
public sealed class GltfLoader
{
    private readonly JsonElement _root;
    private readonly byte[] _bin;
    private readonly Dictionary<int, Texture?> _images = [];

    public static AvatarModel Load(string path) => Load(File.ReadAllBytes(path));

    public static AvatarModel Load(byte[] glb)
    {
        if (glb.Length < 20 || BinaryPrimitives.ReadUInt32LittleEndian(glb) != 0x46546C67)
            throw new InvalidDataException("No es un fichero glTF binario (.glb/.vrm).");
        int pos = 12;
        JsonDocument? json = null;
        byte[] bin = [];
        while (pos + 8 <= glb.Length)
        {
            int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(pos));
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(pos + 4));
            if (pos + 8 + len > glb.Length) throw new InvalidDataException("Fichero truncado.");
            if (type == 0x4E4F534A) json = JsonDocument.Parse(glb.AsMemory(pos + 8, len));
            else if (type == 0x004E4942 && bin.Length == 0) bin = glb.AsSpan(pos + 8, len).ToArray();
            pos += 8 + ((len + 3) & ~3);
        }
        if (json == null) throw new InvalidDataException("Falta el bloque JSON.");
        using (json) return new GltfLoader(json.RootElement.Clone(), bin).Build();
    }

    private GltfLoader(JsonElement root, byte[] bin) { _root = root; _bin = bin; }

    private static JsonElement? Get(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : null;

    private static IEnumerable<JsonElement> Items(JsonElement? e) =>
        e is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    private static int Int(JsonElement e, string name, int def = -1) =>
        Get(e, name) is { ValueKind: JsonValueKind.Number } v ? v.GetInt32() : def;

    private static float Flt(JsonElement e, string name, float def) =>
        Get(e, name) is { ValueKind: JsonValueKind.Number } v ? v.GetSingle() : def;

    private AvatarModel Build()
    {
        var m = new AvatarModel();
        var vrm1 = Get(Get(_root, "extensions") ?? default, "VRMC_vrm");
        var vrm0 = Get(Get(_root, "extensions") ?? default, "VRM");
        if (vrm0 != null && vrm1 == null) m.RootTransform = Matrix4x4.CreateRotationY(MathF.PI);

        foreach (var mat in Items(Get(_root, "materials"))) m.Materials.Add(ReadMaterial(mat));
        foreach (var mesh in Items(Get(_root, "meshes"))) m.Meshes.Add(ReadMesh(mesh));
        foreach (var skin in Items(Get(_root, "skins"))) m.Skins.Add(ReadSkin(skin));

        var nodes = Items(Get(_root, "nodes")).ToList();
        foreach (var n in nodes)
        {
            var node = new Node { Name = Get(n, "name")?.GetString() ?? "", Mesh = Int(n, "mesh"), Skin = Int(n, "skin") };
            if (Get(n, "matrix") is { ValueKind: JsonValueKind.Array } ma && ma.GetArrayLength() == 16)
            {
                var f = ma.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                var mx = new Matrix4x4(f[0], f[1], f[2], f[3], f[4], f[5], f[6], f[7], f[8], f[9], f[10], f[11], f[12], f[13], f[14], f[15]);
                if (Matrix4x4.Decompose(mx, out var s, out var r, out var t)) { node.Scale = s; node.Rotation = r; node.Translation = t; }
            }
            else
            {
                if (Get(n, "translation") is { } tr) node.Translation = Vec3(tr);
                if (Get(n, "rotation") is { } ro) { var q = ro.EnumerateArray().Select(x => x.GetSingle()).ToArray(); node.Rotation = Quaternion.Normalize(new Quaternion(q[0], q[1], q[2], q[3])); }
                if (Get(n, "scale") is { } sc) node.Scale = Vec3(sc);
            }
            m.Nodes.Add(node);
        }
        for (int i = 0; i < nodes.Count; i++)
            foreach (var c in Items(Get(nodes[i], "children")))
            {
                int ci = c.GetInt32();
                m.Nodes[i].Children.Add(ci);
                m.Nodes[ci].Parent = i;
            }

        if (vrm1 is { } v1) ReadVrm1(m, v1);
        else if (vrm0 is { } v0) ReadVrm0(m, v0);
        m.UpdateWorld();
        return m;
    }

    private static Vector3 Vec3(JsonElement e)
    {
        var f = e.EnumerateArray().Select(x => x.GetSingle()).ToArray();
        return new Vector3(f[0], f[1], f[2]);
    }

    // ---------- VRM ----------

    private static void ReadVrm1(AvatarModel m, JsonElement v)
    {
        m.Title = Get(Get(Get(v, "meta") ?? default, "name") is { } _ ? Get(v, "meta")!.Value : default, "name")?.GetString() ?? "";
        if (Get(Get(v, "humanoid") ?? default, "humanBones") is { ValueKind: JsonValueKind.Object } hb)
            foreach (var b in hb.EnumerateObject())
                if (Int(b.Value, "node") is >= 0 and var ni) m.Humanoid[b.Name] = ni;
        if (Get(Get(v, "expressions") ?? default, "preset") is { ValueKind: JsonValueKind.Object } pre)
            foreach (var ex in pre.EnumerateObject())
            {
                var list = new List<MorphBind>();
                foreach (var bind in Items(Get(ex.Value, "morphTargetBinds")))
                {
                    int node = Int(bind, "node");
                    if (node < 0 || node >= m.Nodes.Count || m.Nodes[node].Mesh < 0) continue;
                    list.Add(new MorphBind(m.Nodes[node].Mesh, Int(bind, "index", 0), Flt(bind, "weight", 1f)));
                }
                if (list.Count > 0) m.Expressions[ex.Name] = list;
            }
        // Expresiones personalizadas (p. ej. las formas propias de un modelo convertido): por su nombre.
        if (Get(Get(v, "expressions") ?? default, "custom") is { ValueKind: JsonValueKind.Object } cus)
            foreach (var ex in cus.EnumerateObject())
            {
                var list = new List<MorphBind>();
                foreach (var bind in Items(Get(ex.Value, "morphTargetBinds")))
                {
                    int node = Int(bind, "node");
                    if (node < 0 || node >= m.Nodes.Count || m.Nodes[node].Mesh < 0) continue;
                    list.Add(new MorphBind(m.Nodes[node].Mesh, Int(bind, "index", 0), Flt(bind, "weight", 1f)));
                }
                if (list.Count > 0 && !m.Expressions.ContainsKey(ex.Name)) m.Expressions[ex.Name] = list;
            }
    }

    private static readonly Dictionary<string, string> Vrm0Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["blink"] = "blink", ["joy"] = "happy", ["angry"] = "angry", ["sorrow"] = "sad", ["fun"] = "relaxed",
        ["a"] = "aa", ["i"] = "ih", ["u"] = "ou", ["e"] = "ee", ["o"] = "oh", ["blink_l"] = "blinkLeft", ["blink_r"] = "blinkRight",
    };

    private static void ReadVrm0(AvatarModel m, JsonElement v)
    {
        m.Title = Get(Get(v, "meta") ?? default, "title")?.GetString() ?? "";
        foreach (var b in Items(Get(Get(v, "humanoid") ?? default, "humanBones")))
            if (Get(b, "bone")?.GetString() is { } name && Int(b, "node") is >= 0 and var ni) m.Humanoid[name] = ni;
        foreach (var g in Items(Get(Get(v, "blendShapeMaster") ?? default, "blendShapeGroups")))
        {
            if (Get(g, "presetName")?.GetString() is not { } pn || !Vrm0Names.TryGetValue(pn, out var name)) continue;
            var list = new List<MorphBind>();
            foreach (var bind in Items(Get(g, "binds")))
                list.Add(new MorphBind(Int(bind, "mesh"), Int(bind, "index", 0), Flt(bind, "weight", 100f) / 100f));
            if (list.Count > 0) m.Expressions[name] = list;
        }
    }

    // ---------- Materiales ----------

    private Material ReadMaterial(JsonElement e)
    {
        var mat = new Material { DoubleSided = Get(e, "doubleSided")?.GetBoolean() ?? false, Cutoff = Flt(e, "alphaCutoff", 0.5f) };
        mat.Alpha = Get(e, "alphaMode")?.GetString() switch { "MASK" => AlphaMode.Mask, "BLEND" => AlphaMode.Blend, _ => AlphaMode.Opaque };
        if (Get(e, "pbrMetallicRoughness") is { } pbr)
        {
            if (Get(pbr, "baseColorFactor") is { } bc)
            {
                var f = bc.EnumerateArray().Select(x => x.GetSingle()).ToArray();
                mat.BaseColor = new Vector4(f[0], f[1], f[2], f[3]);
            }
            if (Get(pbr, "baseColorTexture") is { } bt && Int(bt, "index") is >= 0 and var ti)
                mat.Texture = TextureOf(ti);
        }
        return mat;
    }

    private Texture? TextureOf(int textureIndex)
    {
        var tex = Items(Get(_root, "textures")).ElementAtOrDefault(textureIndex);
        int src = tex.ValueKind == JsonValueKind.Object ? Int(tex, "source") : -1;
        if (src < 0) return null;
        if (_images.TryGetValue(src, out var cached)) return cached;
        Texture? result = null;
        var img = Items(Get(_root, "images")).ElementAtOrDefault(src);
        if (img.ValueKind == JsonValueKind.Object && Int(img, "bufferView") is >= 0 and var bv)
            result = PngDecoder.TryDecode(ViewBytes(bv)) ?? JpegDecoder.TryDecode(ViewBytes(bv));   // otros formatos: sin textura (solo color base)
        return _images[src] = result;
    }

    // ---------- Geometría ----------

    private ReadOnlySpan<byte> ViewBytes(int view)
    {
        var bv = Items(Get(_root, "bufferViews")).ElementAt(view);
        return _bin.AsSpan(Int(bv, "byteOffset", 0), Int(bv, "byteLength", 0));
    }

    private static int Comps(string type) => type switch
    {
        "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT2" => 4, "MAT3" => 9, "MAT4" => 16, _ => 1,
    };

    /// <summary>Lee un accessor como floats (normaliza enteros si procede; admite sparse).</summary>
    private float[] ReadAccessor(int index, out int comps)
    {
        var acc = Items(Get(_root, "accessors")).ElementAt(index);
        comps = Comps(Get(acc, "type")?.GetString() ?? "SCALAR");
        int count = Int(acc, "count", 0);
        int ct = Int(acc, "componentType", 5126);
        bool norm = Get(acc, "normalized")?.GetBoolean() ?? false;
        var result = new float[count * comps];
        if (Int(acc, "bufferView") is >= 0 and var bvIndex)
        {
            var bv = Items(Get(_root, "bufferViews")).ElementAt(bvIndex);
            int off = Int(bv, "byteOffset", 0) + Int(acc, "byteOffset", 0);
            int size = CompSize(ct);
            int stride = Int(bv, "byteStride", 0);
            if (stride == 0) stride = size * comps;
            for (int i = 0; i < count; i++)
                for (int c = 0; c < comps; c++)
                    result[i * comps + c] = ReadComp(_bin, off + i * stride + c * size, ct, norm);
        }
        if (Get(acc, "sparse") is { } sp)
        {
            int n = Int(sp, "count", 0);
            var si = Get(sp, "indices")!.Value; var sv = Get(sp, "values")!.Value;
            var ibv = Items(Get(_root, "bufferViews")).ElementAt(Int(si, "bufferView"));
            var vbv = Items(Get(_root, "bufferViews")).ElementAt(Int(sv, "bufferView"));
            int io = Int(ibv, "byteOffset", 0) + Int(si, "byteOffset", 0), ict = Int(si, "componentType", 5125);
            int vo = Int(vbv, "byteOffset", 0) + Int(sv, "byteOffset", 0), size = CompSize(ct);
            for (int i = 0; i < n; i++)
            {
                int target = (int)ReadComp(_bin, io + i * CompSize(ict), ict, false);
                for (int c = 0; c < comps; c++)
                    result[target * comps + c] = ReadComp(_bin, vo + (i * comps + c) * size, ct, norm);
            }
        }
        return result;
    }

    private static int CompSize(int ct) => ct switch { 5120 or 5121 => 1, 5122 or 5123 => 2, _ => 4 };

    private static float ReadComp(byte[] b, int o, int ct, bool norm) => ct switch
    {
        5120 => norm ? Math.Max((sbyte)b[o] / 127f, -1f) : (sbyte)b[o],
        5121 => norm ? b[o] / 255f : b[o],
        5122 => norm ? Math.Max(BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(o)) / 32767f, -1f) : BinaryPrimitives.ReadInt16LittleEndian(b.AsSpan(o)),
        5123 => norm ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o)) / 65535f : BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(o)),
        5125 => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(o)),
        _ => BinaryPrimitives.ReadSingleLittleEndian(b.AsSpan(o)),
    };

    private Mesh ReadMesh(JsonElement e)
    {
        var mesh = new Mesh();
        foreach (var p in Items(Get(e, "primitives")))
        {
            if (Int(p, "mode", 4) != 4) continue;
            var at = Get(p, "attributes");
            if (at is null || Int(at.Value, "POSITION") < 0) continue;
            var prim = new Primitive { Material = Int(p, "material") };
            var pos = ReadAccessor(Int(at.Value, "POSITION"), out _);
            prim.Positions = Vec3s(pos);
            int vc = prim.Positions.Length;
            if (Int(at.Value, "NORMAL") is >= 0 and var ni) prim.Normals = Vec3s(ReadAccessor(ni, out _));
            if (Int(at.Value, "TEXCOORD_0") is >= 0 and var ui)
            {
                var uv = ReadAccessor(ui, out _);
                prim.Uvs = new Vector2[vc];
                for (int i = 0; i < vc; i++) prim.Uvs[i] = new Vector2(uv[i * 2], uv[i * 2 + 1]);
            }
            if (Int(at.Value, "JOINTS_0") is >= 0 and var ji && Int(at.Value, "WEIGHTS_0") is >= 0 and var wi)
            {
                prim.Joints = ReadAccessor(ji, out _).Select(f => (ushort)f).ToArray();
                prim.Weights = ReadAccessor(wi, out _);
            }
            if (Int(p, "indices") is >= 0 and var ii) prim.Indices = ReadAccessor(ii, out _).Select(f => (int)f).ToArray();
            else prim.Indices = Enumerable.Range(0, vc).ToArray();
            if (prim.Normals.Length != vc) prim.Normals = ComputeNormals(prim.Positions, prim.Indices);
            var morphs = new List<Vector3[]>();
            foreach (var t in Items(Get(p, "targets")))
                morphs.Add(Int(t, "POSITION") is >= 0 and var mi ? Vec3s(ReadAccessor(mi, out _)) : new Vector3[vc]);
            prim.Morphs = morphs.ToArray();
            mesh.Primitives.Add(prim);
        }
        int n = mesh.Primitives.Count == 0 ? 0 : mesh.Primitives.Max(x => x.Morphs.Length);
        mesh.MorphWeights = new float[n];
        return mesh;
    }

    private static Vector3[] Vec3s(float[] f)
    {
        var r = new Vector3[f.Length / 3];
        for (int i = 0; i < r.Length; i++) r[i] = new Vector3(f[i * 3], f[i * 3 + 1], f[i * 3 + 2]);
        return r;
    }

    internal static Vector3[] ComputeNormals(Vector3[] pos, int[] idx)
    {
        var n = new Vector3[pos.Length];
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            var fn = Vector3.Cross(pos[idx[i + 1]] - pos[idx[i]], pos[idx[i + 2]] - pos[idx[i]]);
            n[idx[i]] += fn; n[idx[i + 1]] += fn; n[idx[i + 2]] += fn;
        }
        for (int i = 0; i < n.Length; i++) n[i] = n[i].LengthSquared() > 0 ? Vector3.Normalize(n[i]) : Vector3.UnitY;
        return n;
    }

    private Skin ReadSkin(JsonElement e)
    {
        var skin = new Skin { Joints = Items(Get(e, "joints")).Select(j => j.GetInt32()).ToArray() };
        skin.InverseBind = new Matrix4x4[skin.Joints.Length];
        if (Int(e, "inverseBindMatrices") is >= 0 and var ai)
        {
            var f = ReadAccessor(ai, out _);
            for (int i = 0; i < skin.Joints.Length && i * 16 + 15 < f.Length; i++)
            {
                int o = i * 16;
                skin.InverseBind[i] = new Matrix4x4(f[o], f[o + 1], f[o + 2], f[o + 3], f[o + 4], f[o + 5], f[o + 6], f[o + 7],
                    f[o + 8], f[o + 9], f[o + 10], f[o + 11], f[o + 12], f[o + 13], f[o + 14], f[o + 15]);
            }
        }
        else Array.Fill(skin.InverseBind, Matrix4x4.Identity);
        return skin;
    }
}
