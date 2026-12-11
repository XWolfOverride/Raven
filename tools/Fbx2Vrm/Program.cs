using Fbx2Vrm;

const string Help = """
fbx2vrm - convierte un modelo FBX (binario) con esqueleto humanoide en un .vrm (VRM 1.0)

Uso: fbx2vrm <entrada.fbx> [salida.vrm] [opciones]
  --armature <nombre>   objeto armadura (por defecto, la que tiene un hueso 'Hips')
  --textures <carpeta>  carpeta de texturas (por defecto ../textures, ./textures o junto al FBX)
  --tex <material>=<fichero>   fuerza la textura de un material (repetible)
  --exclude <malla>     excluye una malla (repetible); por defecto Outline, Spear, iPad
  --include-props       no excluye Spear ni iPad
  --blend <material>    material con transparencia (repetible)   --mask <material>  recorte por alfa
  --height <metros>     altura final del modelo (si no, se usa la unidad del FBX)
  --title <texto> --author <texto>   metadatos
  --info                solo muestra lo que se encontraría
""";

if (args.Length == 0 || args[0] is "-h" or "--help") { Console.WriteLine(Help); return args.Length == 0 ? 1 : 0; }
var opt = new Options();
var pos = new List<string>();
bool info = false;
for (int i = 0; i < args.Length; i++)
{
    string a = args[i];
    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"Falta el valor de {a}");
    switch (a)
    {
        case "--armature": opt.Armature = Next(); break;
        case "--textures": opt.TextureDir = Next(); break;
        case "--tex": { var kv = Next().Split('=', 2); opt.Textures[kv[0]] = kv[1]; break; }
        case "--exclude": opt.Exclude.Add(Next()); break;
        case "--include-props": opt.IncludeProps = true; opt.Exclude.Remove("Spear"); opt.Exclude.Remove("iPad"); break;
        case "--blend": opt.Blend.Add(Next()); break;
        case "--mask": opt.Mask.Add(Next()); break;
        case "--height": opt.Height = double.Parse(Next(), System.Globalization.CultureInfo.InvariantCulture); break;
        case "--title": opt.Title = Next(); break;
        case "--author": opt.Author = Next(); break;
        case "--info": info = true; break;
        default: pos.Add(a); break;
    }
}
if (pos.Count == 0) { Console.Error.WriteLine(Help); return 1; }
opt.Input = pos[0];
opt.Output = pos.Count > 1 ? pos[1] : Path.ChangeExtension(pos[0], ".vrm");

try
{
    var model = Converter.Read(opt);
    foreach (var l in model.Log) Console.WriteLine(l);
    Console.WriteLine($"huesos: {model.Bones.Count(b => b.Keep)} de {model.Bones.Count}; mallas: {model.Meshes.Count}; materiales: {model.Materials.Count}");
    foreach (var m in model.Meshes)
        Console.WriteLine($"  {m.Name}: {m.Prims.Sum(p => p.Pos.Length)} vértices, {m.Prims.Sum(p => p.Indices.Length) / 3} triángulos, {m.Shapes.Count} formas");
    foreach (var mat in model.Materials) Console.WriteLine($"  material {mat.Name}: {(mat.TextureFile == null ? "(sin textura)" : Path.GetFileName(mat.TextureFile))}");
    var hb = model.Bones.Where(b => b.Keep).Select(b => (b.Name, Vrm: Humanoid.Map(b.Name))).Where(x => x.Vrm != null).ToList();
    Console.WriteLine($"humanoide: {hb.Count} huesos mapeados");
    foreach (var req in new[] { "hips", "spine", "head", "leftUpperLeg", "rightUpperLeg", "leftLowerLeg", "rightLowerLeg", "leftFoot", "rightFoot", "leftUpperArm", "rightUpperArm", "leftLowerArm", "rightLowerArm", "leftHand", "rightHand" })
        if (!hb.Any(x => x.Vrm == req)) Console.WriteLine($"  AVISO: falta el hueso obligatorio {req}");
    if (info) return 0;
    var glb = VrmWriter.Write(model, opt);
    File.WriteAllBytes(opt.Output, glb);
    Console.WriteLine($"escrito {opt.Output} ({glb.Length / 1024} KB)");
    return 0;
}
catch (Exception e) when (e is InvalidDataException or ArgumentException or IOException)
{
    Console.Error.WriteLine("error: " + e.Message);
    return 1;
}
