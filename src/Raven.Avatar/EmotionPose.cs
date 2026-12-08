namespace Raven.Avatar;

/// <summary>Cómo se ve una emoción: expresiones de la cara, postura de la cabeza y qué hace la mirada.</summary>
/// <param name="Expressions">Expresión VRM (happy, angry, sad, relaxed, surprised…) → peso 0..1.</param>
/// <param name="HeadPitch">Radianes; positivo = cabeza hacia abajo.</param>
/// <param name="HeadRoll">Radianes; ladeo de la cabeza.</param>
/// <param name="GazeYaw">Sesgo de la mirada (radianes, positivo = hacia la derecha de la pantalla).</param>
/// <param name="GazePitch">Sesgo de la mirada (positivo = abajo).</param>
/// <param name="Wander">Cuánto vaga la mirada por su cuenta (0..1).</param>
/// <param name="CursorFollow">Cuánto sigue al ratón (0..1): enfadada lo clava, aburrida apenas.</param>
public sealed record EmotionPose(
    IReadOnlyDictionary<string, float> Expressions, float HeadPitch = 0, float HeadRoll = 0,
    float GazeYaw = 0, float GazePitch = 0, float Wander = 0, float CursorFollow = 1)
{
    private static readonly Dictionary<string, EmotionPose> Table = new(StringComparer.OrdinalIgnoreCase)
    {
        ["neutral"] = new(new Dictionary<string, float>(), 0, 0, 0, 0, 0.1f, 1f),
        ["happy"] = new(new Dictionary<string, float> { ["happy"] = 0.8f }, -0.02f, 0.03f, 0, 0, 0.1f, 1f),
        ["playful"] = new(new Dictionary<string, float> { ["happy"] = 0.6f }, -0.03f, 0.14f, 0, 0, 0.2f, 1f),
        ["smug"] = new(new Dictionary<string, float> { ["happy"] = 0.3f, ["relaxed"] = 0.5f }, -0.06f, -0.06f, 0, 0.05f, 0.05f, 0.8f),
        ["surprised"] = new(new Dictionary<string, float> { ["surprised"] = 0.9f }, -0.05f, 0, 0, 0, 0, 1f),
        ["thinking"] = new(new Dictionary<string, float> { ["relaxed"] = 0.15f }, 0.02f, 0.08f, -0.35f, -0.25f, 0.25f, 0.15f),
        ["bored"] = new(new Dictionary<string, float> { ["relaxed"] = 0.55f }, 0.10f, 0.05f, 0, 0.1f, 0.6f, 0.3f),
        ["sad"] = new(new Dictionary<string, float> { ["sad"] = 0.8f }, 0.12f, 0, 0, 0.2f, 0.15f, 0.4f),
        ["annoyed"] = new(new Dictionary<string, float> { ["angry"] = 0.4f }, 0.03f, -0.05f, 0.25f, 0, 0.1f, 0.6f),
        ["angry"] = new(new Dictionary<string, float> { ["angry"] = 0.9f }, 0.06f, 0, 0, 0, 0, 1f),
    };

    public static EmotionPose Neutral => Table["neutral"];

    /// <summary>La pose de una emoción por nombre; neutra si no existe.</summary>
    public static EmotionPose For(string name) => Table.TryGetValue(name, out var p) ? p : Neutral;
}
