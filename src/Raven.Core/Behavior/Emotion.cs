namespace Raven.Behavior;

/// <summary>Emoción que muestra el avatar. Los nombres (en minúsculas) son los que usa la IA y el dibujo.</summary>
public enum Emotion { Neutral, Happy, Playful, Smug, Surprised, Thinking, Bored, Sad, Annoyed, Angry }

public static class Emotions
{
    private static readonly Dictionary<string, Emotion> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["neutral"] = Emotion.Neutral, ["calm"] = Emotion.Neutral, ["tranquila"] = Emotion.Neutral,
        ["happy"] = Emotion.Happy, ["joy"] = Emotion.Happy, ["feliz"] = Emotion.Happy, ["contenta"] = Emotion.Happy,
        ["playful"] = Emotion.Playful, ["jueguetona"] = Emotion.Playful, ["fun"] = Emotion.Playful, ["mischievous"] = Emotion.Playful,
        ["smug"] = Emotion.Smug, ["satisfied"] = Emotion.Smug, ["presumida"] = Emotion.Smug,
        ["surprised"] = Emotion.Surprised, ["surprise"] = Emotion.Surprised, ["sorprendida"] = Emotion.Surprised,
        ["thinking"] = Emotion.Thinking, ["curious"] = Emotion.Thinking, ["pensativa"] = Emotion.Thinking,
        ["bored"] = Emotion.Bored, ["boring"] = Emotion.Bored, ["aburrida"] = Emotion.Bored,
        ["sad"] = Emotion.Sad, ["triste"] = Emotion.Sad,
        ["annoyed"] = Emotion.Annoyed, ["irritated"] = Emotion.Annoyed, ["picada"] = Emotion.Annoyed, ["molesta"] = Emotion.Annoyed,
        ["angry"] = Emotion.Angry, ["mad"] = Emotion.Angry, ["enfadada"] = Emotion.Angry, ["enfadado"] = Emotion.Angry,
    };

    /// <summary>Tolerante con mayúsculas y sinónimos; null si no se reconoce.</summary>
    public static Emotion? Parse(string? text) =>
        text is not null && Aliases.TryGetValue(text.Trim(), out var e) ? e : null;

    public static string Name(Emotion e) => e.ToString().ToLowerInvariant();

    public static readonly string[] AllNames = [.. Enum.GetValues<Emotion>().Select(Name)];
}
