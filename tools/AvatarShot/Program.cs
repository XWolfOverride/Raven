using System.IO.Compression;
using Raven.Avatar;

const string Help = "avatar-shot <modelo.vrm|glb> <salida.png> [--size N] [--expr nombre=peso]... [--emotion nombre] [--list]";
if (args.Length < 2 && !(args.Length == 2)) { Console.WriteLine(Help); }
if (args.Length < 1) return 1;

var model = GltfLoader.Load(args[0]);
bool list = args.Contains("--list");
Console.WriteLine($"{model.Title}: {model.Nodes.Count} nodos, {model.Meshes.Count} mallas, {model.Humanoid.Count} huesos humanoides, {model.Expressions.Count} expresiones");
if (list)
{
    Console.WriteLine("humanoide: " + string.Join(", ", model.Humanoid.Keys.Order()));
    Console.WriteLine("expresiones: " + string.Join(", ", model.Expressions.Keys.Order()));
    if (args.Length < 2) return 0;
}
int size = 700; int[]? crop = null;
var anim = new Animator(model);
for (int i = 2; i < args.Length; i++)
{
    if (args[i] == "--size") size = int.Parse(args[++i]);
    else if (args[i] == "--expr") { var kv = args[++i].Split('=', 2); anim.SetExpression(kv[0], float.Parse(kv[1], System.Globalization.CultureInfo.InvariantCulture)); }
    else if (args[i] == "--crop") crop = args[++i].Split(',').Select(int.Parse).ToArray();
    else if (args[i] == "--emotion") anim.SetEmotion(args[++i]);
}
for (int t = 0; t < 30; t++) anim.Update(t / 30.0);   // deja asentar los suavizados
unsafe
{
    using var r = AvatarRenderers.Create(model, size, size, out var note);
    if (note != null) Console.WriteLine(note);
    var buf = new byte[size * size * 4];
    fixed (byte* p = buf) r.Render(p);
    Console.WriteLine("dibujado con " + r.Name);
    // compone sobre gris claro (alfa premultiplicado BGRA) y guarda PNG RGB
    int cx = crop?[0] ?? 0, cy = crop?[1] ?? 0, cw = crop?[2] ?? size, ch = crop?[3] ?? size;
    var raw = new byte[ch * (cw * 3 + 1)];
    for (int y = 0; y < ch; y++)
    {
        int ro = y * (cw * 3 + 1);
        raw[ro] = 0;
        for (int x = 0; x < cw; x++)
        {
            int s = ((y + cy) * size + x + cx) * 4, a = buf[s + 3];
            int bg = 215;
            raw[ro + 1 + x * 3] = (byte)Math.Min(255, buf[s + 2] + bg * (255 - a) / 255);
            raw[ro + 2 + x * 3] = (byte)Math.Min(255, buf[s + 1] + bg * (255 - a) / 255);
            raw[ro + 3 + x * 3] = (byte)Math.Min(255, buf[s] + bg * (255 - a) / 255);
        }
    }
    WritePng(args[1], cw, ch, raw);
}
return 0;

static void WritePng(string path, int w, int h, byte[] raw)
{
    using var fs = File.Create(path);
    fs.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    void Chunk(string type, byte[] data)
    {
        var len = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        fs.Write(len);
        var td = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(td, 0); data.CopyTo(td, 4);
        fs.Write(td);
        uint crc = 0xFFFFFFFF;
        foreach (var b in td) { crc ^= b; for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1; }
        var cb = new byte[4]; System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(cb, ~crc);
        fs.Write(cb);
    }
    var ihdr = new byte[13];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr, w);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4), h);
    ihdr[8] = 8; ihdr[9] = 2;
    Chunk("IHDR", ihdr);
    using var ms = new MemoryStream();
    using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
    Chunk("IDAT", ms.ToArray());
    Chunk("IEND", []);
}
