using System.Numerics;
using System.Text.RegularExpressions;

namespace Fbx2Vrm;

public sealed class Options
{
    public string Input = "";
    public string Output = "";
    public string? TextureDir;
    public string? Armature;
    public double? Height;                       // metros; si no se da se usa la unidad del FBX
    public string Title = "";
    public string Author = "";
    public bool IncludeProps;
    public HashSet<string> Exclude = new(StringComparer.OrdinalIgnoreCase) { "Outline", "Spear", "iPad" };
    public Dictionary<string, string> Textures = new(StringComparer.OrdinalIgnoreCase);   // material → fichero
    public HashSet<string> Blend = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Mask = new(StringComparer.OrdinalIgnoreCase);
    public bool Verbose;
}

/// <summary>Un hueso del esqueleto ya con su pose de reposo en el mundo.</summary>
public sealed class Bone
{
    public FbxObject Obj = null!;
    public string Name => Obj.Name;
    public Bone? Parent;
    public Matrix4x4 World = Matrix4x4.Identity;
    public bool HasLink;                  // el mundo viene de TransformLink (pose de reposo exacta)
    public bool Weighted;
    public bool Keep;
    public int Node = -1;                 // índice de nodo glTF
    public int Joint = -1;                // índice en skin.joints
}

public sealed class OutPrimitive
{
    public int Material;
    public Vector3[] Pos = [];
    public Vector3[] Nrm = [];
    public Vector2[] Uv = [];
    public ushort[] Joints = [];          // 4 por vértice, índices de hueso FBX (se reasignan al escribir)
    public float[] Weights = [];
    public int[] Indices = [];
    public Vector3[][] Morphs = [];       // [forma][vértice]
}

public sealed class OutMesh
{
    public string Name = "";
    public List<OutPrimitive> Prims = [];
    public List<string> Shapes = [];      // nombre de cada forma morfológica (mismo orden que Morphs)
}

public sealed class OutMaterial
{
    public string Name = "";
    public Vector4 Color = Vector4.One;
    public string? TextureFile;
    public string Alpha = "OPAQUE";
    public bool DoubleSided = true;
}

/// <summary>Resultado de leer el FBX: huesos, mallas y materiales listos para escribir.</summary>
public sealed class Model
{
    public List<Bone> Bones = [];
    public List<OutMesh> Meshes = [];
    public List<OutMaterial> Materials = [];
    public List<string> Log = [];
}

public static class Converter
{
    public static Model Read(Options opt)
    {
        var (root, _) = FbxReader.Read(File.ReadAllBytes(opt.Input));
        var sc = new FbxScene(root);
        var model = new Model();

        // ---- armadura
        FbxObject? arm = opt.Armature != null
            ? sc.Of("Model").FirstOrDefault(m => m.Name.Equals(opt.Armature, StringComparison.OrdinalIgnoreCase))
            : sc.Of("Model", "Null").FirstOrDefault(n => Descend(n).Any(b => b.Sub == "LimbNode" && b.Name.Equals("Hips", StringComparison.OrdinalIgnoreCase)));
        if (arm == null) throw new InvalidDataException("No encuentro la armadura (use --armature <nombre>). Candidatas: " +
            string.Join(", ", sc.Of("Model", "Null").Where(n => n.Kids.Any(k => k.Sub == "LimbNode")).Select(n => n.Name)));

        var boneOf = new Dictionary<long, Bone>();
        foreach (var o in Descend(arm).Where(o => o.Sub == "LimbNode"))
        {
            var b = new Bone { Obj = o };
            boneOf[o.Id] = b; model.Bones.Add(b);
        }
        foreach (var b in model.Bones)
            if (b.Obj.Parents.FirstOrDefault(p => p.Class == "Model") is { } po && boneOf.TryGetValue(po.Id, out var pb)) b.Parent = pb;

        // ---- poses de reposo: TransformLink de los clusters
        var geos = new List<(FbxObject Mesh, FbxObject Geo, FbxObject Skin)>();
        foreach (var m in sc.Of("Model", "Mesh"))
        {
            if (opt.Exclude.Contains(m.Name) && !(opt.IncludeProps && m.Name is "Spear" or "iPad")) continue;
            var geo = m.Kids.FirstOrDefault(k => k.Class == "Geometry");
            var skin = geo?.Kids.FirstOrDefault(k => k.Class == "Deformer" && k.Sub == "Skin");
            if (geo == null || skin == null) continue;
            var clusters = skin.Kids.Where(k => k.Sub == "Cluster").ToList();
            if (clusters.Count == 0 || !clusters.Any(c => c.Kids.Any(k => boneOf.ContainsKey(k.Id)))) continue;
            geos.Add((m, geo, skin));
            foreach (var c in clusters)
                if (c.Kids.FirstOrDefault(k => boneOf.ContainsKey(k.Id)) is { } bo)
                {
                    var b = boneOf[bo.Id];
                    b.Weighted = true;
                    if (!b.HasLink && c.Node.Child("TransformLink")?.Array<double>(0) is { Length: 16 } tl)
                    { b.World = Mat(tl); b.HasLink = true; }
                }
        }
        foreach (var b in model.Bones) ResolveWorld(b, boneOf, model);

        // ---- materiales
        var matIndex = new Dictionary<long, int>();
        int MaterialIndex(FbxObject mo)
        {
            if (matIndex.TryGetValue(mo.Id, out var i)) return i;
            var om = new OutMaterial { Name = mo.Name };
            if (mo.Vec("DiffuseColor") is { Length: >= 3 } dc) om.Color = new Vector4((float)dc[0], (float)dc[1], (float)dc[2], 1f);
            om.TextureFile = ResolveTexture(opt, mo);
            matIndex[mo.Id] = model.Materials.Count;
            model.Materials.Add(om);
            return model.Materials.Count - 1;
        }

        // ---- mallas
        foreach (var (mesh, geo, skin) in geos)
        {
            var om = BuildMesh(opt, model, mesh, geo, skin, boneOf, MaterialIndex);
            if (om.Prims.Count > 0) model.Meshes.Add(om);
        }

        // ---- altura y escala
        double unit = sc.UnitScale / 100.0;                      // el FBX guarda centímetros por unidad
        double scale = unit;
        var body = model.Meshes.OrderByDescending(m => m.Shapes.Count).FirstOrDefault();
        var allPos = body?.Prims.SelectMany(p => p.Pos).ToList() ?? [];
        if (allPos.Count > 0)
        {
            double h = allPos.Max(p => p.Y) - allPos.Min(p => p.Y);
            model.Log.Add($"altura del cuerpo ({body!.Name}) en unidades del FBX: {h:0.###} (unidad del FBX = {sc.UnitScale} cm)");
            if (opt.Height is { } want && h > 0) scale = want / h;
            else if (h * unit is >= 1.0 and <= 2.5) { }
            else if (h is >= 1.0 and <= 2.5) { scale = 1; model.Log.Add("las coordenadas parecen estar ya en metros"); }
            else if (h > 0) { scale = 1.55 / h; model.Log.Add("la altura no cuadra con metros: se normaliza a 1,55 m (use --height)"); }
        }
        Rescale(model, (float)scale);
        model.Log.Add($"escala aplicada: {scale:0.#####}");
        if (sc.UpAxis == 2) model.Log.Add("aviso: el FBX es Z-arriba; no se reorienta (no soportado todavía)");
        Prune(model);
        return model;
    }

    private static IEnumerable<FbxObject> Descend(FbxObject o)
    {
        foreach (var k in o.Kids.Where(k => k.Class == "Model"))
        {
            yield return k;
            foreach (var d in Descend(k)) yield return d;
        }
    }

    private static Matrix4x4 Mat(double[] a) => new(
        (float)a[0], (float)a[1], (float)a[2], (float)a[3], (float)a[4], (float)a[5], (float)a[6], (float)a[7],
        (float)a[8], (float)a[9], (float)a[10], (float)a[11], (float)a[12], (float)a[13], (float)a[14], (float)a[15]);

    // ---------- transformaciones FBX ----------

    private static Matrix4x4 Euler(Vector3 deg, int order)
    {
        var x = Matrix4x4.CreateRotationX(deg.X * MathF.PI / 180f);
        var y = Matrix4x4.CreateRotationY(deg.Y * MathF.PI / 180f);
        var z = Matrix4x4.CreateRotationZ(deg.Z * MathF.PI / 180f);
        return order switch
        {
            1 => x * z * y, 2 => y * z * x, 3 => y * x * z, 4 => z * x * y, 5 => z * y * x, _ => x * y * z,
        };
    }

    private static Vector3 V3(double[]? v, Vector3 def) => v is { Length: >= 3 } ? new Vector3((float)v[0], (float)v[1], (float)v[2]) : def;

    /// <summary>Transformación local de un Model (convención de filas: mundo = local × mundo del padre).</summary>
    public static Matrix4x4 Local(FbxObject o)
    {
        var t = V3(o.Vec("Lcl Translation"), Vector3.Zero);
        var r = V3(o.Vec("Lcl Rotation"), Vector3.Zero);
        var s = V3(o.Vec("Lcl Scaling"), Vector3.One);
        var pre = V3(o.Vec("PreRotation"), Vector3.Zero);
        var post = V3(o.Vec("PostRotation"), Vector3.Zero);
        var rp = V3(o.Vec("RotationPivot"), Vector3.Zero);
        var sp = V3(o.Vec("ScalingPivot"), Vector3.Zero);
        var roff = V3(o.Vec("RotationOffset"), Vector3.Zero);
        var soff = V3(o.Vec("ScalingOffset"), Vector3.Zero);
        int order = o.Vec("RotationOrder") is { Length: >= 1 } ro ? (int)ro[0] : 0;
        Matrix4x4 Tr(Vector3 v) => Matrix4x4.CreateTranslation(v);
        Matrix4x4.Invert(Euler(post, 0), out var postInv);
        return Tr(-sp) * Matrix4x4.CreateScale(s) * Tr(sp) * Tr(soff) * Tr(-rp) * postInv * Euler(r, order) * Euler(pre, 0) * Tr(rp) * Tr(roff) * Tr(t);
    }

    private static void ResolveWorld(Bone b, Dictionary<long, Bone> all, Model model)
    {
        if (b.HasLink) return;
        if (b.Parent != null) { ResolveWorld(b.Parent, all, model); b.World = Local(b.Obj) * b.Parent.World; }
        else
        {
            // sin padre-hueso: se acumula la cadena de Models (la armadura puede llevar escala/rotación)
            var m = Local(b.Obj);
            var p = b.Obj.Parents.FirstOrDefault(x => x.Class == "Model");
            while (p != null) { m *= Local(p); p = p.Parents.FirstOrDefault(x => x.Class == "Model"); }
            b.World = m;
        }
        b.HasLink = true;
    }

    private static Matrix4x4 WorldOf(FbxObject model)
    {
        var m = Local(model);
        var p = model.Parents.FirstOrDefault(x => x.Class == "Model");
        while (p != null) { m *= Local(p); p = p.Parents.FirstOrDefault(x => x.Class == "Model"); }
        return m;
    }

    // ---------- texturas ----------

    private static string? ResolveTexture(Options opt, FbxObject mat)
    {
        string name = mat.Name;
        if (opt.Textures.TryGetValue(name, out var forced)) return forced;
        var dirs = new List<string>();
        if (opt.TextureDir != null) dirs.Add(opt.TextureDir);
        var inDir = Path.GetDirectoryName(Path.GetFullPath(opt.Input))!;
        dirs.Add(Path.Combine(inDir, "..", "textures")); dirs.Add(Path.Combine(inDir, "textures")); dirs.Add(inDir);
        var files = dirs.Where(Directory.Exists).SelectMany(d => Directory.GetFiles(d)).ToList();
        string? Find(Func<string, bool> pred) => files.FirstOrDefault(f => pred(Path.GetFileName(f)));
        static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");

        // textura conectada en el FBX (nombre de fichero relativo)
        foreach (var t in mat.Kids.Where(k => k.Class == "Texture" && k.PropOf.TryGetValue(mat.Id, out var pr) && pr == "DiffuseColor"))
            if (t.Node.Child("RelativeFilename")?.Str(0) is { Length: > 0 } rel)
                if (Find(f => f.Equals(Path.GetFileName(rel.Replace('\\', '/')), StringComparison.OrdinalIgnoreCase)) is { } hit) return hit;

        var mUv = Regex.Match(name, @"^UV(\d)_");
        if (mUv.Success) return Find(f => Regex.IsMatch(f, $@"UV{mUv.Groups[1].Value}_Albedo", RegexOptions.IgnoreCase));
        return Find(f => Norm(Path.GetFileNameWithoutExtension(f)).StartsWith(Norm(name), StringComparison.Ordinal));
    }

    // ---------- mallas ----------

    private static OutMesh BuildMesh(Options opt, Model model, FbxObject mesh, FbxObject geo, FbxObject skin,
        Dictionary<long, Bone> boneOf, Func<FbxObject, int> materialIndex)
    {
        var output = new OutMesh { Name = mesh.Name };
        var cps = geo.Node.Child("Vertices")?.Array<double>(0) ?? [];
        var pvi = geo.Node.Child("PolygonVertexIndex")?.Array<int>(0) ?? [];
        int cpCount = cps.Length / 3;

        // matriz geometría → mundo en la pose de reposo
        var clusters = skin.Kids.Where(k => k.Sub == "Cluster").ToList();
        // El Transform del cluster no sirve de forma fiable (lo escriben en otro espacio): se usa la matriz mundial del objeto.
        var xform = WorldOf(mesh);
        // La geometría (GeometricTranslation/Rotation/Scaling) también cuenta si existe.
        Matrix4x4 geoLocal = Matrix4x4.Identity;
        if (mesh.Vec("GeometricTranslation") != null || mesh.Vec("GeometricRotation") != null || mesh.Vec("GeometricScaling") != null)
            geoLocal = Matrix4x4.CreateScale(V3(mesh.Vec("GeometricScaling"), Vector3.One)) * Euler(V3(mesh.Vec("GeometricRotation"), Vector3.Zero), 0)
                       * Matrix4x4.CreateTranslation(V3(mesh.Vec("GeometricTranslation"), Vector3.Zero));
        var toWorld = geoLocal * xform;
        Matrix4x4.Invert(toWorld, out var inv);
        var nmat = Matrix4x4.Transpose(inv);

        var wpos = new Vector3[cpCount];
        for (int i = 0; i < cpCount; i++) wpos[i] = Vector3.Transform(new Vector3((float)cps[i * 3], (float)cps[i * 3 + 1], (float)cps[i * 3 + 2]), toWorld);

        // pesos por punto de control (4 mayores)
        var infl = new List<(int Bone, float W)>?[cpCount];
        var boneList = model.Bones;
        foreach (var c in clusters)
        {
            var bo = c.Kids.FirstOrDefault(k => boneOf.ContainsKey(k.Id));
            if (bo == null) continue;
            int bi = boneList.IndexOf(boneOf[bo.Id]);
            var idx = c.Node.Child("Indexes")?.Array<int>(0) ?? [];
            var w = c.Node.Child("Weights")?.Array<double>(0) ?? [];
            for (int i = 0; i < idx.Length && i < w.Length; i++)
                if (w[i] > 0.0001 && idx[i] >= 0 && idx[i] < cpCount) (infl[idx[i]] ??= []).Add((bi, (float)w[i]));
        }

        // capas
        FbxNode? L(string n) => geo.Node.Child(n);
        var ln = L("LayerElementNormal"); var lu = L("LayerElementUV"); var lm = L("LayerElementMaterial");
        var nrmArr = ln?.Child("Normals")?.Array<double>(0) ?? [];
        var nrmIdx = ln?.Child("NormalsIndex")?.Array<int>(0) ?? [];
        var uvArr = lu?.Child("UV")?.Array<double>(0) ?? [];
        var uvIdx = lu?.Child("UVIndex")?.Array<int>(0) ?? [];
        var matArr = lm?.Child("Materials")?.Array<int>(0) ?? [];
        string nMap = ln?.Child("MappingInformationType")?.Str(0) ?? "", nRef = ln?.Child("ReferenceInformationType")?.Str(0) ?? "";
        string uMap = lu?.Child("MappingInformationType")?.Str(0) ?? "", uRef = lu?.Child("ReferenceInformationType")?.Str(0) ?? "";
        string mMap = lm?.Child("MappingInformationType")?.Str(0) ?? "";

        static long Q(double[] a, int i, int n)
        {
            long h = 17;
            for (int k = 0; k < n; k++) h = h * 1000003 + (i * n + k < a.Length ? (long)Math.Round(a[i * n + k] * 4096) : 0);
            return h;
        }

        static int Pick(string map, string reference, int[] indices, int corner, int cp, int poly)
        {
            int i = map switch { "ByPolygonVertex" => corner, "ByPolygon" => poly, "AllSame" => 0, _ => cp };
            return reference == "IndexToDirect" && indices.Length > 0 && i < indices.Length ? indices[i] : i;
        }

        var materials = mesh.Kids.Where(k => k.Class == "Material").ToList();
        var matIds = materials.Select(materialIndex).ToList();

        var verts = new List<(int Cp, int N, int U)>();
        var vmap = new Dictionary<(int, long, long), int>();
        var trisByMat = new Dictionary<int, List<int>>();
        int corner = 0, poly = 0;
        var cur = new List<int>();
        for (int i = 0; i < pvi.Length; i++)
        {
            int raw = pvi[i];
            int cp = raw < 0 ? ~raw : raw;
            int ni = Pick(nMap, nRef, nrmIdx, corner, cp, poly);
            int ui = Pick(uMap, uRef, uvIdx, corner, cp, poly);
            var key = (cp, Q(nrmArr, ni, 3), Q(uvArr, ui, 2));
            if (!vmap.TryGetValue(key, out int v)) { v = verts.Count; verts.Add((cp, ni, ui)); vmap[key] = v; }
            cur.Add(v);
            corner++;
            if (raw < 0)
            {
                int mi = matArr.Length == 0 ? 0 : (mMap == "AllSame" ? matArr[0] : (poly < matArr.Length ? matArr[poly] : 0));
                if (!trisByMat.TryGetValue(mi, out var list)) trisByMat[mi] = list = [];
                for (int k = 1; k + 1 < cur.Count; k++) { list.Add(cur[0]); list.Add(cur[k]); list.Add(cur[k + 1]); }
                cur.Clear(); poly++;
            }
        }

        // formas morfológicas
        var shapes = new List<(string Name, Dictionary<int, Vector3> Delta)>();
        foreach (var bs in geo.Kids.Where(k => k.Class == "Deformer" && k.Sub == "BlendShape"))
            foreach (var ch in bs.Kids.Where(k => k.Sub == "BlendShapeChannel"))
            {
                var sg = ch.Kids.LastOrDefault(k => k.Class == "Geometry");
                if (sg == null) continue;
                var si = sg.Node.Child("Indexes")?.Array<int>(0) ?? [];
                var sv = sg.Node.Child("Vertices")?.Array<double>(0) ?? [];
                var d = new Dictionary<int, Vector3>();
                for (int i = 0; i < si.Length && i * 3 + 2 < sv.Length; i++)
                {
                    var dv = Vector3.TransformNormal(new Vector3((float)sv[i * 3], (float)sv[i * 3 + 1], (float)sv[i * 3 + 2]), toWorld);
                    if (dv.LengthSquared() > 1e-14f) d[si[i]] = dv;
                }
                if (d.Count > 0) shapes.Add((ch.Name, d));
            }

        foreach (var (mi, tris) in trisByMat.OrderBy(k => k.Key))
        {
            if (mi >= materials.Count) continue;
            if (materials[mi].Name.Equals("Outline", StringComparison.OrdinalIgnoreCase)) continue;   // casco invertido de contorno
            var used = new Dictionary<int, int>();
            var order = new List<int>();
            var idx = new int[tris.Count];
            for (int i = 0; i < tris.Count; i++)
            {
                if (!used.TryGetValue(tris[i], out int nv)) { nv = order.Count; used[tris[i]] = nv; order.Add(tris[i]); }
                idx[i] = nv;
            }
            var p = new OutPrimitive { Material = matIds[mi], Indices = idx };
            int n = order.Count;
            p.Pos = new Vector3[n]; p.Nrm = new Vector3[n]; p.Uv = new Vector2[n];
            p.Joints = new ushort[n * 4]; p.Weights = new float[n * 4];
            for (int i = 0; i < n; i++)
            {
                var (cp, ni, ui) = verts[order[i]];
                p.Pos[i] = wpos[cp];
                if (ni * 3 + 2 < nrmArr.Length)
                {
                    var nn = Vector3.TransformNormal(new Vector3((float)nrmArr[ni * 3], (float)nrmArr[ni * 3 + 1], (float)nrmArr[ni * 3 + 2]), nmat);
                    p.Nrm[i] = nn.LengthSquared() > 0 ? Vector3.Normalize(nn) : Vector3.UnitY;
                }
                else p.Nrm[i] = Vector3.UnitY;
                if (ui * 2 + 1 < uvArr.Length) p.Uv[i] = new Vector2((float)uvArr[ui * 2], 1f - (float)uvArr[ui * 2 + 1]);
                var inf = infl[cp];
                if (inf != null)
                {
                    var top = inf.OrderByDescending(x => x.W).Take(4).ToList();
                    float sum = top.Sum(x => x.W);
                    for (int k = 0; k < top.Count; k++) { p.Joints[i * 4 + k] = (ushort)top[k].Bone; p.Weights[i * 4 + k] = top[k].W / sum; }
                }
                else { p.Joints[i * 4] = (ushort)boneList.IndexOf(boneList.First(b => b.Weighted)); p.Weights[i * 4] = 1f; }
            }
            p.Morphs = new Vector3[shapes.Count][];
            for (int s = 0; s < shapes.Count; s++)
            {
                var arr = new Vector3[n];
                for (int i = 0; i < n; i++)
                    if (shapes[s].Delta.TryGetValue(verts[order[i]].Cp, out var dv)) arr[i] = dv;
                p.Morphs[s] = arr;
            }
            output.Prims.Add(p);
        }
        // se descartan las formas que no mueven nada en esta malla
        var keep = Enumerable.Range(0, shapes.Count).Where(s => output.Prims.Any(p => p.Morphs[s].Any(v => v.LengthSquared() > 0))).ToList();
        foreach (var p in output.Prims) p.Morphs = keep.Select(s => p.Morphs[s]).ToArray();
        output.Shapes = keep.Select(s => shapes[s].Name).ToList();
        return output;
    }

    private static void Rescale(Model m, float s)
    {
        foreach (var b in m.Bones)
        {
            // el mundo de FBX trae la escala del objeto armadura (p. ej. ×100): se deja solo giro y posición
            if (Matrix4x4.Decompose(b.World, out _, out var rot, out var tr)) b.World = Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(tr * s);
            else { var w = b.World; w.Translation *= s; b.World = w; }
        }
        foreach (var me in m.Meshes)
            foreach (var p in me.Prims)
            {
                for (int i = 0; i < p.Pos.Length; i++) p.Pos[i] *= s;
                foreach (var mo in p.Morphs) for (int i = 0; i < mo.Length; i++) mo[i] *= s;
            }
    }

    private static void Prune(Model m)
    {
        var used = new HashSet<int>();
        foreach (var me in m.Meshes) foreach (var p in me.Prims)
                for (int i = 0; i < p.Joints.Length; i++) if (p.Weights[i] > 0) used.Add(p.Joints[i]);
        for (int i = 0; i < m.Bones.Count; i++)
            if (used.Contains(i) || Humanoid.Map(m.Bones[i].Name) != null)
                for (var b = m.Bones[i]; b != null && !b.Keep; b = b.Parent) b.Keep = true;
    }
}
