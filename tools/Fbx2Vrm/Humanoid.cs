using System.Text.RegularExpressions;

namespace Fbx2Vrm;

/// <summary>Correspondencia de nombres de hueso habituales con los huesos humanoides de VRM 1.0.</summary>
public static class Humanoid
{
    private static readonly (string Pattern, string Vrm)[] Singles =
    [
        (@"^hips$", "hips"), (@"^spine$", "spine"), (@"^chest$", "chest"), (@"^upper ?chest$", "upperChest"),
        (@"^neck$", "neck"), (@"^head$", "head"), (@"^jaw$", "jaw"),
    ];

    private static readonly (string Part, string Vrm)[] Sided =
    [
        ("shoulder", "Shoulder"), ("arm", "UpperArm"), ("upper ?arm", "UpperArm"), ("elbow", "LowerArm"), ("forearm|lower ?arm", "LowerArm"),
        ("wrist|hand", "Hand"), ("leg|upper ?leg|thigh", "UpperLeg"), ("knee|lower ?leg|calf", "LowerLeg"), ("ankle|foot", "Foot"), ("toes?", "Toes"),
        ("eye", "Eye"),
    ];

    private static readonly string[] Fingers = ["Thumb", "Index", "Middle", "Ring", "Little"];

    /// <summary>Nombre VRM 1.0 (camelCase) del hueso o null si no es humanoide.</summary>
    public static string? Map(string name)
    {
        string n = name.Trim().ToLowerInvariant();
        foreach (var (pat, vrm) in Singles) if (Regex.IsMatch(n, pat)) return vrm;

        // lado: "Left arm", "arm_L", "arm.L", "Eye_L"
        string? side = null; string core = n;
        var m = Regex.Match(n, @"^(left|right)[ _.-]*(.+)$");
        if (m.Success) { side = m.Groups[1].Value; core = m.Groups[2].Value; }
        else if ((m = Regex.Match(n, @"^(.+?)[ _.-]+(l|r)$")).Success) { side = m.Groups[2].Value == "l" ? "left" : "right"; core = m.Groups[1].Value; }
        if (side == null) return null;
        side = side == "left" ? "left" : "right";

        for (int f = 0; f < Fingers.Length; f++)
        {
            var fm = Regex.Match(core, $"^{Fingers[f].ToLowerInvariant()}(?:finger)?(\\d)$");
            if (!fm.Success) continue;
            int seg = fm.Groups[1].Value[0] - '0';
            if (f == 0)   // Thumb0/1/2 o Thumb1/2/3
            {
                bool zero = true;   // se resuelve por quien llame: Thumb0 → Metacarpal; si la serie empieza en 1, Proximal
                _ = zero;
                return side + "Thumb" + (seg switch { 0 => "Metacarpal", 1 => "Proximal", 2 => "Distal", _ => "Distal" });
            }
            return side + Fingers[f] + (seg switch { 1 => "Proximal", 2 => "Intermediate", _ => "Distal" });
        }
        foreach (var (part, vrm) in Sided)
            if (Regex.IsMatch(core, $"^(?:{part})$")) return side + vrm;
        return null;
    }
}
