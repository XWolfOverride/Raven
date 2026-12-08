using System.Numerics;

namespace Raven.Avatar;

/// <summary>
/// Dibujado por CPU de un <see cref="AvatarModel"/> en BGRA con alfa premultiplicado.
/// Mismo contrato que tendrá el dibujado Vulkan (imagen con alfa lista para la ventana en capas).
/// </summary>
public sealed unsafe class Rasterizer
{
    private readonly AvatarModel _m;
    private readonly int _w, _h, _ss;
    private readonly uint[] _color;   // BGRA premultiplicado a resolución de supermuestreo
    private readonly float[] _depth;
    private Matrix4x4 _view, _proj;

    public Rasterizer(AvatarModel model, int width, int height, int supersample = 2)
    {
        _m = model; _w = width; _h = height; _ss = Math.Max(1, supersample);
        _color = new uint[_w * _ss * _h * _ss];
        _depth = new float[_color.Length];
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
        _view = Matrix4x4.CreateLookAt(c + new Vector3(0, 0, dist), c, Vector3.UnitY);
        _proj = Matrix4x4.CreatePerspectiveFieldOfView(fov, _w / (float)_h, dist * 0.1f, dist * 4);
    }

    private IEnumerable<(Vector3[] Pos, Vector3[] Nor, Primitive Prim)> Posed(bool withMorph)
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
                var weights = mesh.MorphWeights;
                Action<int> vertex = i =>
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
                };
                if (n > 3000) Parallel.For(0, n, vertex); else for (int i = 0; i < n; i++) vertex(i);

                yield return (pos, nor, p);
            }
        }
    }

    /// <summary>Dibuja el estado actual del modelo en <paramref name="dst"/> (BGRA premultiplicado, w*h*4 bytes).</summary>
    public void Render(byte* dst)
    {
        Array.Clear(_color);
        Array.Fill(_depth, float.MaxValue);
        var items = Posed(withMorph: true).Select(i => Project(i.Pos, i.Nor, i.Prim)).ToList();
        int H = _h * _ss, bands = Math.Max(1, Math.Min(Environment.ProcessorCount, 8));
        Parallel.For(0, bands, b =>
        {
            int y0 = H * b / bands, y1 = H * (b + 1) / bands - 1;
            foreach (var pass in new[] { AlphaMode.Opaque, AlphaMode.Mask, AlphaMode.Blend })
                foreach (var p in items)
                    if ((p.Mat?.Alpha ?? AlphaMode.Opaque) == pass) DrawPrimitive(p, pass, y0, y1);
        });
        Downsample(dst);
    }

    private sealed record Projected(float[] Sx, float[] Sy, float[] Sz, float[] Iw, Vector3[] Nor, Primitive Prim, Material? Mat);

    private Projected Project(Vector3[] pos, Vector3[] nor, Primitive prim)
    {
        int W = _w * _ss, H = _h * _ss;
        var vp = _view * _proj;
        int n = pos.Length;
        var sx = new float[n]; var sy = new float[n]; var sz = new float[n]; var iw = new float[n];
        for (int i = 0; i < n; i++)
        {
            var c = Vector4.Transform(new Vector4(pos[i], 1), vp);
            iw[i] = c.W > 1e-4f ? 1f / c.W : 0f;
            sx[i] = (c.X * iw[i] * 0.5f + 0.5f) * W;
            sy[i] = (1 - (c.Y * iw[i] * 0.5f + 0.5f)) * H;
            sz[i] = c.Z * iw[i];
        }
        var mat = prim.Material >= 0 && prim.Material < _m.Materials.Count ? _m.Materials[prim.Material] : null;
        return new Projected(sx, sy, sz, iw, nor, prim, mat);
    }

    private void DrawPrimitive(Projected pr, AlphaMode pass, int bandY0, int bandY1)
    {
        int W = _w * _ss;
        var (sx, sy, sz, iw, nor, prim, mat) = pr;
        var baseC = mat?.BaseColor ?? new Vector4(0.8f, 0.8f, 0.8f, 1f);
        var tex = mat?.Texture;
        bool dbl = mat?.DoubleSided ?? false;
        var light = Vector3.Normalize(new Vector3(0.35f, 0.55f, 0.75f));
        var idx = prim.Indices;
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            int a = idx[t], b = idx[t + 1], c = idx[t + 2];
            if (iw[a] == 0 || iw[b] == 0 || iw[c] == 0) continue;
            float area = (sx[b] - sx[a]) * (sy[c] - sy[a]) - (sx[c] - sx[a]) * (sy[b] - sy[a]);
            if (area == 0) continue;
            bool back = area > 0;   // pantalla con Y hacia abajo: CCW de cara = área negativa
            if (back && !dbl) continue;
            int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(sx[a], MathF.Min(sx[b], sx[c]))));
            int x1 = Math.Min(W - 1, (int)MathF.Ceiling(MathF.Max(sx[a], MathF.Max(sx[b], sx[c]))));
            int y0 = Math.Max(bandY0, (int)MathF.Floor(MathF.Min(sy[a], MathF.Min(sy[b], sy[c]))));
            int y1 = Math.Min(bandY1, (int)MathF.Ceiling(MathF.Max(sy[a], MathF.Max(sy[b], sy[c]))));
            float inv = 1f / area;
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float w0 = ((sx[b] - px) * (sy[c] - py) - (sx[c] - px) * (sy[b] - py)) * inv;
                    float w1 = ((sx[c] - px) * (sy[a] - py) - (sx[a] - px) * (sy[c] - py)) * inv;
                    float w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    float z = w0 * sz[a] + w1 * sz[b] + w2 * sz[c];
                    int o = y * W + x;
                    if (z >= _depth[o]) continue;
                    // interpolación con corrección de perspectiva
                    float pa = w0 * iw[a], pb = w1 * iw[b], pc = w2 * iw[c];
                    float ps = pa + pb + pc;
                    if (ps <= 0) continue;
                    pa /= ps; pb /= ps; pc /= ps;
                    var col = baseC;
                    if (tex != null && prim.Uvs.Length > 0)
                    {
                        var uv = prim.Uvs[a] * pa + prim.Uvs[b] * pb + prim.Uvs[c] * pc;
                        col *= Sample(tex, uv.X, uv.Y);
                    }
                    if (pass == AlphaMode.Mask && col.W < (mat?.Cutoff ?? 0.5f)) continue;
                    if (pass != AlphaMode.Blend) col.W = 1;
                    var nn = Vector3.Normalize(nor[a] * pa + nor[b] * pb + nor[c] * pc);
                    if (back) nn = -nn;
                    float shade = 0.62f + 0.38f * MathF.Max(0, Vector3.Dot(nn, light));
                    float r = Math.Min(1, col.X * shade), g = Math.Min(1, col.Y * shade), bl = Math.Min(1, col.Z * shade), al = col.W;
                    if (pass == AlphaMode.Blend)
                    {
                        uint d = _color[o];
                        float k = 1 - al;
                        uint nb = Pack(bl * al * 255 + (d & 255) * k), ng = Pack(g * al * 255 + ((d >> 8) & 255) * k),
                             nr = Pack(r * al * 255 + ((d >> 16) & 255) * k), na = Pack(al * 255 + (d >> 24) * k);
                        _color[o] = nb | (ng << 8) | (nr << 16) | (na << 24);
                    }
                    else
                    {
                        _color[o] = Pack(bl * 255) | (Pack(g * 255) << 8) | (Pack(r * 255) << 16) | 0xFF000000u;
                        _depth[o] = z;
                    }
                }
        }
    }

    private static uint Pack(float v) => (uint)Math.Clamp((int)(v + 0.5f), 0, 255);

    private static Vector4 Sample(Texture t, float u, float v)
    {
        u -= MathF.Floor(u); v -= MathF.Floor(v);
        int x = Math.Min(t.Width - 1, (int)(u * t.Width)), y = Math.Min(t.Height - 1, (int)(v * t.Height));
        int o = (y * t.Width + x) * 4;
        return new Vector4(t.Rgba[o], t.Rgba[o + 1], t.Rgba[o + 2], t.Rgba[o + 3]) / 255f;
    }

    private void Downsample(byte* dst)
    {
        int W = _w * _ss;
        int div = _ss * _ss;
        for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                uint b = 0, g = 0, r = 0, a = 0;
                for (int j = 0; j < _ss; j++)
                    for (int i = 0; i < _ss; i++)
                    {
                        uint p = _color[(y * _ss + j) * W + x * _ss + i];
                        b += p & 255; g += (p >> 8) & 255; r += (p >> 16) & 255; a += p >> 24;
                    }
                byte* o = dst + (y * _w + x) * 4;
                o[0] = (byte)(b / div); o[1] = (byte)(g / div); o[2] = (byte)(r / div); o[3] = (byte)(a / div);
            }
    }
}
