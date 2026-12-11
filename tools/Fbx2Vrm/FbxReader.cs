using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Fbx2Vrm;

/// <summary>Nodo del árbol de un FBX binario: nombre, propiedades y nodos hijos.</summary>
public sealed class FbxNode
{
    public string Name { get; init; } = "";
    public List<object> Props { get; } = [];
    public List<FbxNode> Children { get; } = [];

    public FbxNode? Child(string name) => Children.FirstOrDefault(c => c.Name == name);
    public IEnumerable<FbxNode> All(string name) => Children.Where(c => c.Name == name);

    public long Long(int i) => Props[i] switch
    {
        long l => l, int n => n, short s => s, byte b => b, double d => (long)d, float f => (long)f, _ => 0,
    };

    public double Double(int i) => Props[i] switch
    {
        double d => d, float f => f, long l => l, int n => n, short s => s, byte b => b, _ => 0,
    };

    public string Str(int i) => i < Props.Count && Props[i] is string s ? s : "";
    public T[] Array<T>(int i) => i < Props.Count && Props[i] is T[] a ? a : [];
}

/// <summary>Lector de FBX binario (versiones 7.x). Solo lee; no escribe.</summary>
public static class FbxReader
{
    private const string Magic = "Kaydara FBX Binary  \0";

    public static (FbxNode Root, int Version) Read(byte[] data)
    {
        if (data.Length < 27 || Encoding.ASCII.GetString(data, 0, 21) != Magic)
            throw new InvalidDataException("No es un FBX binario (los FBX en texto no se admiten).");
        int version = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(23));
        var root = new FbxNode { Name = "" };
        int pos = 27;
        while (pos < data.Length)
        {
            var n = ReadNode(data, ref pos, version);
            if (n == null) break;
            root.Children.Add(n);
        }
        return (root, version);
    }

    private static FbxNode? ReadNode(byte[] d, ref int pos, int version)
    {
        bool wide = version >= 7500;
        long end, numProps, listLen;
        int head;
        if (wide)
        {
            if (pos + 25 > d.Length) return null;
            end = (long)BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(pos));
            numProps = (long)BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(pos + 8));
            listLen = (long)BinaryPrimitives.ReadUInt64LittleEndian(d.AsSpan(pos + 16));
            head = 24;
        }
        else
        {
            if (pos + 13 > d.Length) return null;
            end = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(pos));
            numProps = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(pos + 4));
            listLen = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(pos + 8));
            head = 12;
        }
        int nameLen = d[pos + head];
        if (end == 0) { pos += head + 1; return null; }       // registro nulo: fin de la lista
        var node = new FbxNode { Name = Encoding.UTF8.GetString(d, pos + head + 1, nameLen) };
        int p = pos + head + 1 + nameLen;
        for (long i = 0; i < numProps; i++) node.Props.Add(ReadProp(d, ref p));
        while (p < end)
        {
            var c = ReadNode(d, ref p, version);
            if (c == null) break;
            node.Children.Add(c);
        }
        pos = (int)end;
        return node;
    }

    private static object ReadProp(byte[] d, ref int p)
    {
        char t = (char)d[p++];
        switch (t)
        {
            case 'Y': { var v = BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(p)); p += 2; return v; }
            case 'C': return d[p++] != 0 ? (byte)1 : (byte)0;
            case 'I': { var v = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p)); p += 4; return v; }
            case 'F': { var v = BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(p)); p += 4; return v; }
            case 'D': { var v = BinaryPrimitives.ReadDoubleLittleEndian(d.AsSpan(p)); p += 8; return v; }
            case 'L': { var v = BinaryPrimitives.ReadInt64LittleEndian(d.AsSpan(p)); p += 8; return v; }
            case 'S':
            case 'R':
            {
                int len = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p)); p += 4;
                var bytes = d.AsSpan(p, len); p += len;
                if (t == 'R') return bytes.ToArray();
                // Los nombres usan "Nombre\0\x01Clase": se conserva tal cual y la escena lo separa.
                return Encoding.UTF8.GetString(bytes);
            }
            case 'f': return ReadArray<float>(d, ref p, 4);
            case 'd': return ReadArray<double>(d, ref p, 8);
            case 'l': return ReadArray<long>(d, ref p, 8);
            case 'i': return ReadArray<int>(d, ref p, 4);
            case 'b': return ReadArray<byte>(d, ref p, 1);
            default: throw new InvalidDataException($"Tipo de propiedad FBX desconocido '{t}'.");
        }
    }

    private static T[] ReadArray<T>(byte[] d, ref int p, int size) where T : unmanaged
    {
        int count = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p));
        int enc = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p + 4));
        int clen = (int)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p + 8));
        p += 12;
        var result = new T[count];
        var dst = System.Runtime.InteropServices.MemoryMarshal.AsBytes(result.AsSpan());
        if (enc == 0) d.AsSpan(p, count * size).CopyTo(dst);
        else
        {
            using var ms = new MemoryStream(d, p, clen);
            using var z = new ZLibStream(ms, CompressionMode.Decompress);
            int got = 0;
            while (got < dst.Length)
            {
                int n = z.Read(dst[got..]);
                if (n <= 0) break;
                got += n;
            }
        }
        p += clen;
        return result;
    }
}
