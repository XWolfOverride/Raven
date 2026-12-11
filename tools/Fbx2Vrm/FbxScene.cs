using System.Numerics;

namespace Fbx2Vrm;

/// <summary>Objeto de la sección Objects del FBX con sus conexiones.</summary>
public sealed class FbxObject
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string Class { get; init; } = "";     // Model, Geometry, Deformer, Material, Texture, Video…
    public string Sub { get; init; } = "";       // Mesh, LimbNode, Skin, Cluster, BlendShape…
    public FbxNode Node { get; init; } = null!;
    public List<FbxObject> Parents { get; } = [];
    public List<FbxObject> Kids { get; } = [];
    /// <summary>Conexiones OP: propiedad del padre (p. ej. DiffuseColor) → hijo.</summary>
    public Dictionary<long, string> PropOf { get; } = [];

    /// <summary>Valor numérico de una entrada de Properties70.</summary>
    public double[]? Vec(string prop)
    {
        var p = Node.Child("Properties70")?.All("P").FirstOrDefault(x => x.Str(0) == prop);
        if (p == null || p.Props.Count < 5) return null;
        var r = new double[p.Props.Count - 4];
        for (int i = 0; i < r.Length; i++) r[i] = p.Double(i + 4);
        return r;
    }

    public override string ToString() => $"{Class}/{Sub} '{Name}' #{Id}";
}

public sealed class FbxScene
{
    public Dictionary<long, FbxObject> Objects { get; } = [];
    public FbxNode Root { get; }
    public double UnitScale { get; private set; } = 1;     // cm por unidad
    public int UpAxis { get; private set; } = 1;
    public int UpSign { get; private set; } = 1;
    public int FrontAxis { get; private set; } = 2;
    public int FrontSign { get; private set; } = 1;
    public int CoordAxis { get; private set; }

    public FbxScene(FbxNode root)
    {
        Root = root;
        var gs = root.Child("GlobalSettings")?.Child("Properties70");
        if (gs != null)
            foreach (var p in gs.All("P"))
                switch (p.Str(0))
                {
                    case "UnitScaleFactor": UnitScale = p.Double(4); break;
                    case "UpAxis": UpAxis = (int)p.Double(4); break;
                    case "UpAxisSign": UpSign = (int)p.Double(4); break;
                    case "FrontAxis": FrontAxis = (int)p.Double(4); break;
                    case "FrontAxisSign": FrontSign = (int)p.Double(4); break;
                    case "CoordAxis": CoordAxis = (int)p.Double(4); break;
                }
        var objs = root.Child("Objects");
        if (objs != null)
            foreach (var n in objs.Children)
            {
                if (n.Props.Count < 2) continue;
                var (name, cls) = Split(n.Str(1));
                var o = new FbxObject { Id = n.Long(0), Name = name, Class = n.Name, Sub = n.Str(2), Node = n };
                _ = cls;
                Objects[o.Id] = o;
            }
        var conns = root.Child("Connections");
        if (conns != null)
            foreach (var c in conns.All("C"))
            {
                long child = c.Long(1), parent = c.Long(2);
                if (!Objects.TryGetValue(child, out var co) || !Objects.TryGetValue(parent, out var po)) continue;
                co.Parents.Add(po); po.Kids.Add(co);
                if (c.Str(0) == "OP" && c.Props.Count > 3) co.PropOf[parent] = c.Str(3);
            }
    }

    private static (string Name, string Class) Split(string s)
    {
        int i = s.IndexOf('\0');
        return i < 0 ? (s, "") : (s[..i], s[(i + 2)..]);
    }

    public IEnumerable<FbxObject> Of(string cls, string? sub = null) =>
        Objects.Values.Where(o => o.Class == cls && (sub == null || o.Sub == sub));

    public FbxObject? Parent(FbxObject o, string cls) => o.Parents.FirstOrDefault(p => p.Class == cls);
}
