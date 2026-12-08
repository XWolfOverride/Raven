using System.Numerics;

namespace Raven.Avatar;

public enum AlphaMode { Opaque, Mask, Blend }

/// <summary>Imagen RGBA8 sin premultiplicar.</summary>
public sealed class Texture
{
    public int Width { get; init; }
    public int Height { get; init; }
    public byte[] Rgba { get; init; } = [];
}

public sealed class Material
{
    public Vector4 BaseColor { get; set; } = Vector4.One;
    public Texture? Texture { get; set; }
    public AlphaMode Alpha { get; set; }
    public float Cutoff { get; set; } = 0.5f;
    public bool DoubleSided { get; set; }
}

public sealed class Primitive
{
    public Vector3[] Positions { get; set; } = [];
    public Vector3[] Normals { get; set; } = [];
    public Vector2[] Uvs { get; set; } = [];
    public int[] Indices { get; set; } = [];
    /// <summary>4 huesos por vértice (índices en <see cref="Skin.Joints"/>); vacío si no hay piel.</summary>
    public ushort[] Joints { get; set; } = [];
    public float[] Weights { get; set; } = [];
    /// <summary>Un arreglo de desplazamientos por vértice por cada forma morfológica.</summary>
    public Vector3[][] Morphs { get; set; } = [];
    public int Material { get; set; } = -1;
}

public sealed class Mesh
{
    public List<Primitive> Primitives { get; } = [];
    public float[] MorphWeights { get; set; } = [];
}

public sealed class Skin
{
    public int[] Joints { get; set; } = [];
    public Matrix4x4[] InverseBind { get; set; } = [];
}

public sealed class Node
{
    public string Name { get; set; } = "";
    public int Parent { get; set; } = -1;
    public List<int> Children { get; } = [];
    public Vector3 Translation { get; set; }
    public Quaternion Rotation { get; set; } = Quaternion.Identity;
    public Vector3 Scale { get; set; } = Vector3.One;
    public int Mesh { get; set; } = -1;
    public int Skin { get; set; } = -1;
    public Matrix4x4 World { get; set; } = Matrix4x4.Identity;

    public Matrix4x4 Local =>
        Matrix4x4.CreateScale(Scale) * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Translation);
}

/// <summary>Una forma morfológica de una malla que una expresión activa con cierto peso (0..1).</summary>
public readonly record struct MorphBind(int Mesh, int Index, float Weight);

/// <summary>Avatar listo para animar y dibujar (VRM/glTF o procedural).</summary>
public sealed class AvatarModel
{
    public List<Node> Nodes { get; } = [];
    public List<Mesh> Meshes { get; } = [];
    public List<Skin> Skins { get; } = [];
    public List<Material> Materials { get; } = [];
    /// <summary>Hueso humanoide (nombre VRM en camelCase: head, spine…) → índice de nodo.</summary>
    public Dictionary<string, int> Humanoid { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Expresión (blink, aa, happy…) → formas que mueve.</summary>
    public Dictionary<string, List<MorphBind>> Expressions { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Transformación aplicada a las raíces (VRM 0.x mira hacia −Z: se gira medio giro).</summary>
    public Matrix4x4 RootTransform { get; set; } = Matrix4x4.Identity;
    public string Title { get; set; } = "";

    public IEnumerable<int> Roots => Enumerable.Range(0, Nodes.Count).Where(i => Nodes[i].Parent < 0);

    public void UpdateWorld()
    {
        foreach (var r in Roots) UpdateWorld(r, RootTransform);
    }

    private void UpdateWorld(int i, Matrix4x4 parent)
    {
        var n = Nodes[i];
        n.World = n.Local * parent;
        foreach (var c in n.Children) UpdateWorld(c, n.World);
    }
}
