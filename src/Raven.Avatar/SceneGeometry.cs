using System.Numerics;

namespace Raven.Avatar;

/// <summary>Cámara y geometría ya posada (piel y formas morfológicas) compartidas por los dos dibujos.</summary>
internal sealed class SceneGeometry
{
    private readonly AvatarModel _m;
    private readonly int _w, _h;

    public Matrix4x4 View { get; private set; }
    public Matrix4x4 Proj { get; private set; }
    public Matrix4x4 ViewProj => View * Proj;

    public SceneGeometry(AvatarModel model, int width, int height)
    {
        _m = model; _w = width; _h = height;
        FitCamera();
    }

    /// <summary>Encuadra el cuerpo entero (en pose de reposo) con un margen.</summary>
    private void FitCamera()
    {
        _m.UpdateWorld();
        var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
        foreach (var (pos, _, _) in Posed(withMorph: false))
            foreach (var p in pos) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        if (min.X > max.X) { min = -Vector3.One; max = Vector3.One; }
        var c = (min + max) / 2;
        float h = Math.Max(max.Y - min.Y, (max.X - min.X) * _h / (float)_w) * 1.08f;
        float fov = 24f * MathF.PI / 180f;
        float dist = h / 2 / MathF.Tan(fov / 2);
        View = Matrix4x4.CreateLookAt(c + new Vector3(0, 0, dist), c, Vector3.UnitY);
        Proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, _w / (float)_h, dist * 0.1f, dist * 4);
    }

    /// <summary>Primitivas con posiciones y normales en el espacio del modelo, siempre en el mismo orden.</summary>
    public IEnumerable<(Vector3[] Pos, Vector3[] Nor, Primitive Prim)> Posed(bool withMorph)
    {
        for (int ni = 0; ni < _m.Nodes.Count; ni++)
        {
            var node = _m.Nodes[ni];
            if (node.Mesh < 0 || node.Mesh >= _m.Meshes.Count) continue;
            var mesh = _m.Meshes[node.Mesh];
            Matrix4x4[]? skinM = null;
            if (node.Skin >= 0 && node.Skin < _m.Skins.Count)
            {
                var sk = _m.Skins[node.Skin];
                skinM = new Matrix4x4[sk.Joints.Length];
                for (int j = 0; j < skinM.Length; j++) skinM[j] = sk.InverseBind[j] * _m.Nodes[sk.Joints[j]].World;
            }
            foreach (var p in mesh.Primitives)
            {
                int n = p.Positions.Length;
                var pos = new Vector3[n]; var nor = new Vector3[n];
                void Vertex(int i)
                {
                    var v = p.Positions[i];
                    if (withMorph)
                        for (int k = 0; k < p.Morphs.Length && k < mesh.MorphWeights.Length; k++)
                            if (mesh.MorphWeights[k] > 0) v += p.Morphs[k][i] * mesh.MorphWeights[k];
                    if (skinM != null && p.Joints.Length >= (i + 1) * 4)
                    {
                        Matrix4x4 acc = default; float ws = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            float w = p.Weights[i * 4 + k];
                            if (w <= 0) continue;
                            var sm = skinM[Math.Min(p.Joints[i * 4 + k], skinM.Length - 1)];
                            acc = ws == 0 ? sm * w : acc + sm * w;
                            ws += w;
                        }
                        if (ws > 0) { pos[i] = Vector3.Transform(v, acc); nor[i] = Vector3.Normalize(Vector3.TransformNormal(p.Normals[i], acc)); }
                        else { pos[i] = v; nor[i] = p.Normals[i]; }
                    }
                    else
                    {
                        pos[i] = Vector3.Transform(v, node.World);
                        nor[i] = Vector3.TransformNormal(p.Normals[i], node.World);
                    }
                }
                if (n > 3000) Parallel.For(0, n, Vertex); else for (int i = 0; i < n; i++) Vertex(i);
                yield return (pos, nor, p);
            }
        }
    }
}
