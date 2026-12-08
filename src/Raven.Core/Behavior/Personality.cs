using System.Globalization;

namespace Raven.Behavior;

/// <summary>
/// Cómo es el avatar. Cada rasgo va de 0 a 1 y moldea su ánimo, lo que dice y lo que se atreve a hacer.
/// <c>Notes</c> es texto libre para la IA (cómo habla, manías, de dónde viene).
/// </summary>
public sealed record Personality(
    string Name, double Playful, double Serious, double Temper, double Talkative, double Mischief, double Kindness, string Notes = "")
{
    public static readonly Personality Balanced = new("Equilibrada", 0.4, 0.5, 0.3, 0.5, 0.15, 0.6);
    public static readonly Personality Playful_ = new("Juguetona", 0.9, 0.2, 0.2, 0.8, 0.6, 0.7);
    public static readonly Personality Serious_ = new("Seria", 0.1, 0.9, 0.2, 0.3, 0.0, 0.5);
    public static readonly Personality Grumpy = new("Gruñona", 0.2, 0.5, 0.8, 0.5, 0.3, 0.2);
    public static readonly Personality Mischievous = new("Traviesa", 0.8, 0.2, 0.4, 0.7, 0.9, 0.4);
    public static readonly Personality Kind = new("Amable", 0.5, 0.4, 0.05, 0.6, 0.05, 0.95);

    public static IReadOnlyList<Personality> Presets { get; } = [Balanced, Playful_, Serious_, Grumpy, Mischievous, Kind];

    public Personality Clamp() => this with
    {
        Playful = C(Playful), Serious = C(Serious), Temper = C(Temper), Talkative = C(Talkative), Mischief = C(Mischief), Kindness = C(Kindness),
        Name = string.IsNullOrWhiteSpace(Name) ? "Personalizada" : Name.Trim(),
        Notes = Notes?.Trim() ?? "",
    };

    private static double C(double v) => double.IsNaN(v) ? 0.5 : Math.Clamp(v, 0, 1);

    /// <summary>Descripción para el prompt de la IA (en inglés: los modelos la siguen mejor).</summary>
    public string ToPrompt()
    {
        static string Level(double v) => v switch { < 0.2 => "very low", < 0.4 => "low", < 0.6 => "medium", < 0.8 => "high", _ => "very high" };
        var s = $"Personality \"{Name}\" (traits from 0 to 1): playfulness {F(Playful)} ({Level(Playful)}), seriousness {F(Serious)} ({Level(Serious)}), " +
                $"short temper {F(Temper)} ({Level(Temper)}), talkativeness {F(Talkative)} ({Level(Talkative)}), " +
                $"mischief {F(Mischief)} ({Level(Mischief)}), kindness {F(Kindness)} ({Level(Kindness)}).";
        return string.IsNullOrWhiteSpace(Notes) ? s : s + " Notes about her: " + Notes;
    }

    private static string F(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
}
