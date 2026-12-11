using System.Buffers.Binary;
using System.Text;
using Fbx2Vrm;
using Raven.Avatar;

namespace Raven.Tests;

public class FbxConversionTests
{
    // ---- escritor mínimo de FBX binario 7.4 (solo para las pruebas)
    private sealed class N(string name, params object[] props)
    {
        public readonly string Name = name;
        public readonly object[] Props = props;
        public readonly List<N> Kids = [];
        public N Add(N k) { Kids.Add(k); return this; }
    }

    private static void WriteProp(BinaryWriter w, object p)
    {
        switch (p)
        {
            case long l: w.Write((byte)'L'); w.Write(l); break;
            case int i: w.Write((byte)'I'); w.Write(i); break;
            case double d: w.Write((byte)'D'); w.Write(d); break;
            case string s: { var b = Encoding.UTF8.GetBytes(s); w.Write((byte)'S'); w.Write(b.Length); w.Write(b); break; }
            case int[] ia: w.Write((byte)'i'); w.Write(ia.Length); w.Write(0); w.Write(ia.Length * 4); foreach (var x in ia) w.Write(x); break;
            case double[] da: w.Write((byte)'d'); w.Write(da.Length); w.Write(0); w.Write(da.Length * 8); foreach (var x in da) w.Write(x); break;
            default: throw new NotSupportedException();
        }
    }

    private static void WriteNode(BinaryWriter w, N n)
    {
        long start = w.BaseStream.Position;
        w.Write(0); w.Write(n.Props.Length); w.Write(0);
        var nm = Encoding.ASCII.GetBytes(n.Name);
        w.Write((byte)nm.Length); w.Write(nm);
        long ps = w.BaseStream.Position;
        foreach (var p in n.Props) WriteProp(w, p);
        long plen = w.BaseStream.Position - ps;
        foreach (var k in n.Kids) WriteNode(w, k);
        if (n.Kids.Count > 0) w.Write(new byte[13]);
        long end = w.BaseStream.Position;
        w.BaseStream.Position = start; w.Write((int)end); w.Write(n.Props.Length); w.Write((int)plen);
        w.BaseStream.Position = end;
    }

    private static byte[] Fbx(params N[] top)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0")); w.Write(new byte[] { 0x1A, 0 }); w.Write(7400);
        foreach (var n in top) WriteNode(w, n);
        w.Write(new byte[13]);
        return ms.ToArray();
    }

    private static string Nm(string name, string cls) => name + "\0\u0001" + cls;

    private static byte[] Sample()
    {
        double[] id(double x, double y, double z) => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, x, y, z, 1];
        var objects = new N("Objects")
            .Add(new N("Model", 1L, Nm("Arm", "Model"), "Null"))
            .Add(new N("Model", 2L, Nm("Hips", "Model"), "LimbNode"))
            .Add(new N("Model", 3L, Nm("Head", "Model"), "LimbNode"))
            .Add(new N("Model", 4L, Nm("Body", "Model"), "Mesh"))
            .Add(new N("Geometry", 5L, Nm("Body", "Geometry"), "Mesh")
                .Add(new N("Vertices", new double[] { 0, 0, 0, 1, 0, 0, 0, 2, 0 }))
                .Add(new N("PolygonVertexIndex", new[] { 0, 1, -3 }))
                .Add(new N("LayerElementNormal", 0)
                    .Add(new N("MappingInformationType", "ByPolygonVertex")).Add(new N("ReferenceInformationType", "Direct"))
                    .Add(new N("Normals", new double[] { 0, 0, 1, 0, 0, 1, 0, 0, 1 })))
                .Add(new N("LayerElementUV", 0)
                    .Add(new N("MappingInformationType", "ByPolygonVertex")).Add(new N("ReferenceInformationType", "IndexToDirect"))
                    .Add(new N("UV", new double[] { 0, 0, 1, 0, 0, 1 })).Add(new N("UVIndex", new[] { 0, 1, 2 })))
                .Add(new N("LayerElementMaterial", 0)
                    .Add(new N("MappingInformationType", "AllSame")).Add(new N("ReferenceInformationType", "IndexToDirect"))
                    .Add(new N("Materials", new[] { 0 }))))
            .Add(new N("Deformer", 6L, Nm("Skin", "Deformer"), "Skin"))
            .Add(new N("Deformer", 7L, Nm("Cluster", "SubDeformer"), "Cluster")
                .Add(new N("Indexes", new[] { 0, 1, 2 })).Add(new N("Weights", new double[] { 1, 0.25, 0.25 }))
                .Add(new N("Transform", id(0, 0, 0))).Add(new N("TransformLink", id(0, 1, 0))))
            .Add(new N("Deformer", 8L, Nm("Cluster", "SubDeformer"), "Cluster")
                .Add(new N("Indexes", new[] { 1, 2 })).Add(new N("Weights", new double[] { 0.75, 0.75 }))
                .Add(new N("Transform", id(0, 0, 0))).Add(new N("TransformLink", id(0, 2, 0))))
            .Add(new N("Material", 9L, Nm("Skin", "Material"), ""));
        var conns = new N("Connections");
        void C(long child, long parent) => conns.Add(new N("C", "OO", child, parent));
        C(2, 1); C(3, 2); C(5, 4); C(6, 5); C(7, 6); C(8, 6); C(2, 7); C(3, 8); C(9, 4);
        return Fbx(objects, conns);
    }

    [Fact]
    public void FbxReader_ReadsNodesAndArrays()
    {
        var (root, ver) = FbxReader.Read(Sample());
        Assert.Equal(7400, ver);
        var geo = new FbxScene(root).Of("Geometry").Single();
        Assert.Equal([0, 1, -3], geo.Node.Child("PolygonVertexIndex")!.Array<int>(0));
        Assert.Equal(9, geo.Node.Child("Vertices")!.Array<double>(0).Length);
    }

    [Fact]
    public void Converter_BuildsSkinnedMeshAndHumanoid()
    {
        var path = Path.Combine(Path.GetTempPath(), "raven-fbx-" + Guid.NewGuid().ToString("N") + ".fbx");
        File.WriteAllBytes(path, Sample());
        try
        {
            var opt = new Options { Input = path, Output = path + ".vrm", Height = 1.5 };
            var model = Converter.Read(opt);
            Assert.Single(model.Meshes);
            var prim = Assert.Single(model.Meshes[0].Prims);
            Assert.Equal(3, prim.Pos.Length);
            Assert.Equal(3, prim.Indices.Length);
            // altura pedida: de 0 a 2 unidades → 1,5 m
            Assert.Equal(1.5f, prim.Pos.Max(p => p.Y) - prim.Pos.Min(p => p.Y), 3);
            // los pesos de cada vértice suman 1 y vienen de los dos clusters
            for (int v = 0; v < 3; v++) Assert.Equal(1f, prim.Weights.Skip(v * 4).Take(4).Sum(), 3);

            var vrm = VrmWriter.Write(model, opt);
            var loaded = GltfLoader.Load(vrm);
            Assert.True(loaded.Humanoid.ContainsKey("hips"));
            Assert.True(loaded.Humanoid.ContainsKey("head"));
            Assert.Single(loaded.Meshes);
            Assert.Single(loaded.Skins);
            Assert.Equal(2, loaded.Skins[0].Joints.Length);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("Hips", "hips")]
    [InlineData("Right leg", "rightUpperLeg")]
    [InlineData("Left knee", "leftLowerLeg")]
    [InlineData("Left wrist", "leftHand")]
    [InlineData("Thumb0_R", "rightThumbMetacarpal")]
    [InlineData("IndexFinger2_L", "leftIndexIntermediate")]
    [InlineData("Eye_L", "leftEye")]
    public void Humanoid_MapsCommonNames(string name, string vrm) => Assert.Equal(vrm, Humanoid.Map(name));

    [Theory]
    [InlineData("IK_Thumb.R")]
    [InlineData("FSkirt1_R")]
    [InlineData("Wing1_L")]
    public void Humanoid_IgnoresOtherBones(string name) => Assert.Null(Humanoid.Map(name));

    private const string TinyJpeg =
        "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAIBAQIBAQICAgICAgICAwUDAwMDAwYEBAMFBwYHBwcGBwcICQsJCAgKCAcHCg0KCgsMDAwMBwkODw0MDgsMDAz/2wBDAQICAgMDAwYDAwYMCAcIDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAz/wAARCAAQABADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD4vr5Dr68r5Dr+qP2Zf/NSf9yf/u0f2p+0M/5kH/c3/wC6x//Z";

    [Fact]
    public void JpegDecoder_DecodesBaselineImage()
    {
        var tex = JpegDecoder.TryDecode(Convert.FromBase64String(TinyJpeg));
        Assert.NotNull(tex);
        Assert.Equal(16, tex!.Width);
        Assert.Equal(16, tex.Height);
        int L = (8 * 16 + 3) * 4, R = (8 * 16 + 12) * 4;    // mitad roja y mitad azul
        Assert.True(tex.Rgba[L] > 200 && tex.Rgba[L + 2] < 60, $"izquierda debería ser roja: {tex.Rgba[L]},{tex.Rgba[L + 1]},{tex.Rgba[L + 2]}");
        Assert.True(tex.Rgba[R + 2] > 200 && tex.Rgba[R] < 60, $"derecha debería ser azul: {tex.Rgba[R]},{tex.Rgba[R + 1]},{tex.Rgba[R + 2]}");
    }

    [Fact]
    public void JpegDecoder_RejectsGarbage() => Assert.Null(JpegDecoder.TryDecode(new byte[] { 1, 2, 3, 4, 5 }));
}
