using System.Numerics;

namespace Raven.Avatar;

/// <summary>Animación procedural: respiración, balanceo de cabeza, parpadeo y boca al hablar.</summary>
public sealed class Animator
{
    private readonly AvatarModel _m;
    private readonly Dictionary<int, Quaternion> _rest = [];
    private readonly Dictionary<string, float> _manual = new(StringComparer.OrdinalIgnoreCase);
    private double _nextBlink = 2.5;
    private double _blinkStart = -1;

    public bool Speaking { get; set; }

    public Animator(AvatarModel model)
    {
        _m = model;
        foreach (var i in new[] { "hips", "spine", "chest", "upperChest", "neck", "head", "leftUpperArm", "rightUpperArm", "leftLowerArm", "rightLowerArm" })
            if (_m.Humanoid.TryGetValue(i, out var n)) _rest[n] = _m.Nodes[n].Rotation;
    }

    /// <summary>Fija una expresión a mano (0..1); 0 la quita. Se suma a las automáticas.</summary>
    public void SetExpression(string name, float weight) => _manual[name] = Math.Clamp(weight, 0, 1);

    public void Update(double t)
    {
        Rot("hips", 0, 0.015 * Math.Sin(t * 0.8), 0, 0);
        double breath = Math.Sin(t * 1.9);
        Rot("spine", 0.012 * breath, 0.02 * Math.Sin(t * 0.5), 0, 0);
        Rot("chest", 0.014 * breath, 0, 0, 0);
        Rot("upperChest", 0.01 * breath, 0, 0, 0);
        double talk = Speaking ? 0.5 + 0.5 * Math.Sin(t * 11) * Math.Sin(t * 3.1) : 0;
        Rot("neck", 0.02 * Math.Sin(t * 0.9), 0.05 * Math.Sin(t * 0.45), 0, 0);
        Rot("head", 0.03 * Math.Sin(t * 0.7) + 0.03 * talk, 0.10 * Math.Sin(t * 0.37), 0.02 * Math.Sin(t * 0.55), 0);

        // brazos: de la T a una pose relajada, con un balanceo mínimo
        double sway = 0.03 * Math.Sin(t * 1.3);
        Rot("leftUpperArm", 0.05, 0, 1.15 + sway, 0);
        Rot("rightUpperArm", 0.05, 0, -1.15 - sway, 0);
        Rot("leftLowerArm", 0, -0.25, 0, 0);
        Rot("rightLowerArm", 0, 0.25, 0, 0);

        // parpadeo
        if (_blinkStart < 0 && t >= _nextBlink) _blinkStart = t;
        float blink = 0;
        if (_blinkStart >= 0)
        {
            double k = (t - _blinkStart) / 0.16;
            if (k >= 1) { _blinkStart = -1; _nextBlink = t + 2.0 + 3.5 * Rnd(t); }
            else blink = (float)Math.Sin(k * Math.PI);
        }

        foreach (var mesh in _m.Meshes) Array.Clear(mesh.MorphWeights);
        Apply("blink", blink);
        Apply("aa", (float)(talk * 0.7));
        foreach (var (name, w) in _manual) Apply(name, w);
        _m.UpdateWorld();
    }

    private static double Rnd(double seed) => Math.Abs(Math.Sin(seed * 12.9898) * 43758.5453) % 1.0;

    private void Rot(string bone, double pitch, double yaw, double roll, double _)
    {
        if (!_m.Humanoid.TryGetValue(bone, out var n) || !_rest.TryGetValue(n, out var rest)) return;
        var off = Quaternion.CreateFromYawPitchRoll((float)yaw, (float)pitch, (float)roll);
        _m.Nodes[n].Rotation = Quaternion.Concatenate(off, rest);
    }

    private void Apply(string expr, float w)
    {
        if (w <= 0 || !_m.Expressions.TryGetValue(expr, out var binds)) return;
        foreach (var b in binds)
        {
            if (b.Mesh < 0 || b.Mesh >= _m.Meshes.Count) continue;
            var mw = _m.Meshes[b.Mesh].MorphWeights;
            if (b.Index >= 0 && b.Index < mw.Length) mw[b.Index] = Math.Clamp(mw[b.Index] + w * b.Weight, 0, 1);
        }
    }
}
