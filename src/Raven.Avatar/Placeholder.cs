using System.Numerics;

namespace Raven.Avatar;

/// <summary>Avatar de reserva (un cuervo de formas simples) para cuando no hay VRM. Usa el mismo camino que un VRM.</summary>
public static class Placeholder
{
    public static AvatarModel Raven()
    {
        var m = new AvatarModel { Title = "Raven" };
        int body = Part(m, "body", -1, new(0, 0.9f, 0), Sphere(new(0.42f, 0.5f, 0.38f), 0), Color(0.10f, 0.11f, 0.18f));
        int head = Part(m, "head", body, new(0.0f, 0.62f, 0.12f), Sphere(new(0.26f, 0.26f, 0.26f), 0), Color(0.12f, 0.13f, 0.22f));
        Part(m, "beakTop", head, new(0, -0.02f, 0.30f), Cone(0.11f, 0.30f, 0f), Color(0.30f, 0.30f, 0.34f));
        var lower = Part(m, "beakLow", head, new(0, -0.08f, 0.28f), Cone(0.09f, 0.22f, 0f), Color(0.22f, 0.22f, 0.26f));
        int eyeL = Part(m, "eyeL", head, new(-0.11f, 0.07f, 0.22f), Sphere(new(0.055f, 0.055f, 0.03f), 1), Color(0.95f, 0.85f, 0.45f));
        int eyeR = Part(m, "eyeR", head, new(0.11f, 0.07f, 0.22f), Sphere(new(0.055f, 0.055f, 0.03f), 1), Color(0.95f, 0.85f, 0.45f));
        Part(m, "wingL", body, new(-0.40f, -0.02f, -0.06f), Sphere(new(0.10f, 0.40f, 0.26f), 0), Color(0.07f, 0.08f, 0.14f));
        Part(m, "wingR", body, new(0.40f, -0.02f, -0.06f), Sphere(new(0.10f, 0.40f, 0.26f), 0), Color(0.07f, 0.08f, 0.14f));
        Part(m, "tail", body, new(0, -0.36f, -0.34f), Sphere(new(0.20f, 0.07f, 0.34f), 0), Color(0.06f, 0.07f, 0.12f));
        Part(m, "legL", body, new(-0.14f, -0.66f, 0.02f), Sphere(new(0.04f, 0.22f, 0.04f), 0), Color(0.45f, 0.40f, 0.30f));
        Part(m, "legR", body, new(0.14f, -0.66f, 0.02f), Sphere(new(0.04f, 0.22f, 0.04f), 0), Color(0.45f, 0.40f, 0.30f));

        // parpadeo: las esferas de los ojos se aplastan; boca: el pico inferior baja
        Morph(m, eyeL, p => new Vector3(p.X, -p.Y * 0.9f, p.Z));
        Morph(m, eyeR, p => new Vector3(p.X, -p.Y * 0.9f, p.Z));
        Morph(m, lower, p => new Vector3(0, -0.06f + p.Z * -0.25f, 0));
        m.Expressions["blink"] = [new(m.Nodes[eyeL].Mesh, 0, 1), new(m.Nodes[eyeR].Mesh, 0, 1)];
        m.Expressions["aa"] = [new(m.Nodes[lower].Mesh, 0, 1)];
        m.Humanoid["spine"] = body;
        m.Humanoid["head"] = head;
        m.UpdateWorld();
        return m;
    }

    private static Material Color(float r, float g, float b) => new() { BaseColor = new Vector4(r, g, b, 1) };

    private static int Part(AvatarModel m, string name, int parent, Vector3 at, Primitive geometry, Material mat)
    {
        geometry.Material = m.Materials.Count;
        m.Materials.Add(mat);
        var mesh = new Mesh();
        mesh.Primitives.Add(geometry);
        m.Meshes.Add(mesh);
        var node = new Node { Name = name, Parent = parent, Translation = at, Mesh = m.Meshes.Count - 1 };
        m.Nodes.Add(node);
        int i = m.Nodes.Count - 1;
        if (parent >= 0) m.Nodes[parent].Children.Add(i);
        return i;
    }

    /// <summary>Añade una forma morfológica a la malla del nodo (función de la posición base → desplazamiento).</summary>
    private static void Morph(AvatarModel m, int node, Func<Vector3, Vector3> delta)
    {
        var mesh = m.Meshes[m.Nodes[node].Mesh];
        var prim = mesh.Primitives[0];
        prim.Morphs = [prim.Positions.Select(delta).ToArray()];
        mesh.MorphWeights = new float[1];
    }

    private static Primitive Sphere(Vector3 radius, int _, int seg = 20)
    {
        var pos = new List<Vector3>(); var nor = new List<Vector3>(); var idx = new List<int>();
        for (int y = 0; y <= seg; y++)
            for (int x = 0; x <= seg; x++)
            {
                float a = x / (float)seg * MathF.PI * 2, b = y / (float)seg * MathF.PI;
                var u = new Vector3(MathF.Sin(b) * MathF.Cos(a), MathF.Cos(b), MathF.Sin(b) * MathF.Sin(a));
                pos.Add(u * radius);
                nor.Add(Vector3.Normalize(u / radius));
            }
        for (int y = 0; y < seg; y++)
            for (int x = 0; x < seg; x++)
            {
                int i = y * (seg + 1) + x, j = i + seg + 1;
                idx.AddRange([i, i + 1, j, i + 1, j + 1, j]);
            }
        // orientación: hacia afuera con giro antihorario
        for (int t = 0; t < idx.Count; t += 3) (idx[t + 1], idx[t + 2]) = (idx[t + 2], idx[t + 1]);
        var p = new Primitive { Positions = pos.ToArray(), Normals = nor.ToArray(), Indices = idx.ToArray() };
        return p;
    }

    /// <summary>Cono con la base en z=0 y la punta en z=largo (el pico apunta a +Z).</summary>
    private static Primitive Cone(float radius, float length, float _)
    {
        const int seg = 14;
        var pos = new List<Vector3>(); var nor = new List<Vector3>(); var idx = new List<int>();
        for (int i = 0; i < seg; i++)
        {
            float a = i / (float)seg * MathF.PI * 2;
            var rim = new Vector3(MathF.Cos(a) * radius, MathF.Sin(a) * radius * 0.7f, 0);
            pos.Add(rim);
            nor.Add(Vector3.Normalize(new Vector3(rim.X, rim.Y, radius * 0.5f)));
        }
        pos.Add(new Vector3(0, 0, length)); nor.Add(Vector3.UnitZ);
        for (int i = 0; i < seg; i++) idx.AddRange([i, seg, (i + 1) % seg]);
        for (int t = 0; t < idx.Count; t += 3) (idx[t + 1], idx[t + 2]) = (idx[t + 2], idx[t + 1]);
        return new Primitive { Positions = pos.ToArray(), Normals = nor.ToArray(), Indices = idx.ToArray() };
    }
}
