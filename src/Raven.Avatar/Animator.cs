using System.Numerics;

namespace Raven.Avatar;

/// <summary>
/// Animación procedural: respiración, balanceo de cabeza, parpadeo, boca al hablar, emociones suavizadas y mirada
/// (al ratón o a donde toque). Los ajustes (<see cref="SetEmotion"/>, <see cref="SetGaze"/>…) se pueden llamar desde otro hilo.
/// </summary>
public sealed class Animator
{
    private static readonly string[] Bones =
    [
        "hips", "spine", "chest", "upperChest", "neck", "head", "leftEye", "rightEye",
        "leftUpperArm", "rightUpperArm", "leftLowerArm", "rightLowerArm",
    ];

    private readonly AvatarModel _m;
    private readonly Dictionary<int, Quaternion> _rest = [];
    private readonly Dictionary<string, float> _manual = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, float> _expr = new(StringComparer.OrdinalIgnoreCase);   // pesos actuales (suavizados)
    private readonly object _sync = new();
    private readonly bool _v1;   // VRM 1.0 / sin giro de raíz: los ejes X y Z de los huesos no están invertidos
    private double _nextBlink = 2.5, _blinkStart = -1, _last = -1;
    private EmotionPose _pose = EmotionPose.Neutral;
    private float _pitch, _roll, _bias, _biasP;                      // postura actual (suavizada)
    private float _gazeYaw, _gazePitch, _tYaw, _tPitch;              // mirada actual y objetivo (mirada al ratón)
    private float _wanderYaw, _wanderPitch;

    public bool Speaking { get; set; }

    /// <summary>Cuánto sigue la mirada al objetivo del ratón (0..1); el usuario puede apagarla.</summary>
    public float CursorGaze { get; set; } = 1f;

    public Animator(AvatarModel model)
    {
        _m = model;
        _v1 = model.RootTransform.M11 >= 0;
        foreach (var i in Bones)
            if (_m.Humanoid.TryGetValue(i, out var n)) _rest[n] = _m.Nodes[n].Rotation;
    }

    /// <summary>Fija una expresión a mano (0..1); 0 la quita. Se suma a las automáticas.</summary>
    public void SetExpression(string name, float weight) { lock (_sync) _manual[name] = Math.Clamp(weight, 0, 1); }

    /// <summary>Emoción por nombre (neutral, happy, playful, smug, surprised, thinking, bored, sad, annoyed, angry).</summary>
    public void SetEmotion(string name) { lock (_sync) _pose = EmotionPose.For(name); }

    /// <summary>Hacia dónde mira el ratón respecto a la cabeza: radianes (derecha y abajo positivos).</summary>
    public void SetGaze(float yaw, float pitch)
    {
        lock (_sync) { _tYaw = Math.Clamp(yaw, -0.8f, 0.8f); _tPitch = Math.Clamp(pitch, -0.5f, 0.5f); }
    }

    public void Update(double t)
    {
        EmotionPose pose; float tYaw, tPitch; float follow;
        lock (_sync) { pose = _pose; tYaw = _tYaw; tPitch = _tPitch; follow = CursorGaze; }
        float dt = _last < 0 ? 0 : (float)Math.Clamp(t - _last, 0, 0.1);
        _last = t;
        float k = 1 - MathF.Exp(-dt * 5f);          // suavizado de emociones y postura
        float kg = 1 - MathF.Exp(-dt * 9f);         // la mirada es más rápida

        _pitch += (pose.HeadPitch - _pitch) * k;
        _roll += (pose.HeadRoll - _roll) * k;
        _bias += (pose.GazeYaw - _bias) * k;
        _biasP += (pose.GazePitch - _biasP) * k;
        _wanderYaw = (float)(Math.Sin(t * 0.7) * 0.5 + Math.Sin(t * 1.9 + 1) * 0.3) * pose.Wander * 0.5f;
        _wanderPitch = (float)(Math.Sin(t * 0.9 + 2) * 0.3) * pose.Wander * 0.3f;

        float f = follow * pose.CursorFollow;
        float yawGoal = tYaw * f + _bias + _wanderYaw, pitchGoal = tPitch * f + _biasP + _wanderPitch;
        _gazeYaw += (yawGoal - _gazeYaw) * kg;
        _gazePitch += (pitchGoal - _gazePitch) * kg;

        Rot("hips", 0, 0.015 * Math.Sin(t * 0.8), 0);
        double breath = Math.Sin(t * 1.9);
        Rot("spine", 0.012 * breath, 0.02 * Math.Sin(t * 0.5), 0);
        Rot("chest", 0.014 * breath, 0, 0);
        Rot("upperChest", 0.01 * breath, 0, 0);
        double talk = Speaking ? 0.5 + 0.5 * Math.Sin(t * 11) * Math.Sin(t * 3.1) : 0;
        Rot("neck", 0.02 * Math.Sin(t * 0.9) + _gazePitch * 0.25, 0.05 * Math.Sin(t * 0.45) + _gazeYaw * 0.25, 0);
        Rot("head", 0.03 * Math.Sin(t * 0.7) + 0.03 * talk + _pitch + _gazePitch * 0.45,
            0.10 * Math.Sin(t * 0.37) * (1 - 0.6 * follow) + _gazeYaw * 0.45, 0.02 * Math.Sin(t * 0.55) + _roll);
        Rot("leftEye", _gazePitch * 0.35, _gazeYaw * 0.35, 0);
        Rot("rightEye", _gazePitch * 0.35, _gazeYaw * 0.35, 0);

        // brazos: de la T a una pose relajada, con un balanceo mínimo (valores en el sentido «mundo» del avatar)
        double sway = 0.03 * Math.Sin(t * 1.3);
        Rot("leftUpperArm", -0.05, 0, -(1.15 + sway));
        Rot("rightUpperArm", -0.05, 0, 1.15 + sway);
        Rot("leftLowerArm", 0, -0.25, 0);
        Rot("rightLowerArm", 0, 0.25, 0);

        // parpadeo
        if (_blinkStart < 0 && t >= _nextBlink) _blinkStart = t;
        float blink = 0;
        if (_blinkStart >= 0)
        {
            double kb = (t - _blinkStart) / 0.16;
            if (kb >= 1) { _blinkStart = -1; _nextBlink = t + 2.0 + 3.5 * Rnd(t); }
            else blink = (float)Math.Sin(kb * Math.PI);
        }

        // expresiones: la emoción hacia su objetivo, sin saltos
        foreach (var name in _expr.Keys.Union(pose.Expressions.Keys).ToList())
        {
            float target = pose.Expressions.TryGetValue(name, out var w) ? w : 0;
            float cur = _expr.TryGetValue(name, out var c) ? c : 0;
            cur += (target - cur) * k;
            if (cur < 0.003f && target == 0) _expr.Remove(name); else _expr[name] = cur;
        }

        foreach (var mesh in _m.Meshes) Array.Clear(mesh.MorphWeights);
        Apply("blink", blink * (1 - Math.Min(1, GetExpr("surprised") + GetExpr("relaxed") * 0.3f)));
        Apply("aa", (float)(talk * 0.7));
        foreach (var (name, w) in _expr) Apply(name, w);
        lock (_sync) foreach (var (name, w) in _manual) Apply(name, w);
        _m.UpdateWorld();
    }

    private float GetExpr(string name) => _expr.TryGetValue(name, out var v) ? v : 0;

    private static double Rnd(double seed) => Math.Abs(Math.Sin(seed * 12.9898) * 43758.5453) % 1.0;

    /// <summary>Giro relativo al reposo. Los ángulos están en el sentido del mundo (cabeza abajo = pitch positivo);
    /// en VRM 0.x, con la raíz girada medio giro, los ejes X y Z locales van al revés.</summary>
    private void Rot(string bone, double pitch, double yaw, double roll)
    {
        if (!_m.Humanoid.TryGetValue(bone, out var n) || !_rest.TryGetValue(n, out var rest)) return;
        if (!_v1) { pitch = -pitch; roll = -roll; }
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
