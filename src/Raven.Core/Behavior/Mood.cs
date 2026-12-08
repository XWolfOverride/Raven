namespace Raven.Behavior;

/// <summary>
/// Estado de ánimo que cambia con el tiempo y con lo que pasa (el usuario habla, la ignoran, un pensamiento).
/// Valencia de −1 a 1; el resto de 0 a 1. La personalidad decide la rapidez de cada cambio.
/// </summary>
public sealed class Mood
{
    public double Valence { get; set; }
    public double Arousal { get; set; } = 0.3;
    public double Irritation { get; set; }
    public double Boredom { get; set; }

    /// <summary>Segundos desde que el usuario hizo algo (escribir, mover el ratón sobre ella…).</summary>
    public double IdleSeconds { get; private set; }

    /// <summary>Deja pasar <paramref name="seconds"/> sin que el usuario haga nada.</summary>
    public void Tick(double seconds, Personality p)
    {
        IdleSeconds += seconds;
        // el aburrimiento sube antes en las poco serias; las seria aguantan callada
        Boredom = Math.Min(1, Boredom + seconds * (0.003 + 0.010 * (1 - p.Serious)));
        // con mucho aburrimiento y poca paciencia se pica
        if (Boredom > 0.8) Irritation = Math.Min(1, Irritation + seconds * 0.004 * p.Temper);
        else Irritation = Math.Max(0, Irritation - seconds * 0.01 * (1 - 0.7 * p.Temper));
        double baseline = (p.Kindness - 0.4) * 0.6;
        Valence += (baseline - Valence) * Math.Min(1, seconds * 0.01);
        Arousal += (0.3 - Arousal) * Math.Min(1, seconds * 0.02);
    }

    /// <summary>El usuario escribió o habló con ella.</summary>
    public void UserSpoke(Personality p)
    {
        IdleSeconds = 0;
        Boredom = 0;
        Irritation *= 0.5;
        Valence = Math.Min(1, Valence + 0.1 + 0.1 * p.Kindness);
        Arousal = Math.Min(1, Arousal + 0.2);
    }

    /// <summary>Un pensamiento propio empuja el ánimo (sin tocar lo que el usuario hizo).</summary>
    public void Nudge(Emotion e)
    {
        switch (e)
        {
            case Emotion.Happy: case Emotion.Playful: Valence = Math.Min(1, Valence + 0.15); Boredom *= 0.7; break;
            case Emotion.Smug: Valence = Math.Min(1, Valence + 0.1); break;
            case Emotion.Sad: Valence = Math.Max(-1, Valence - 0.2); break;
            case Emotion.Bored: Boredom = Math.Min(1, Boredom + 0.15); break;
            case Emotion.Annoyed: Irritation = Math.Min(1, Irritation + 0.2); break;
            case Emotion.Angry: Irritation = Math.Min(1, Irritation + 0.35); Valence = Math.Max(-1, Valence - 0.1); break;
            case Emotion.Surprised: Arousal = Math.Min(1, Arousal + 0.4); break;
        }
    }

    /// <summary>La emoción que se le nota ahora.</summary>
    public Emotion Current(Personality p)
    {
        if (Irritation > 0.6) return Emotion.Angry;
        if (Irritation > 0.3) return Emotion.Annoyed;
        if (Boredom > 0.6) return Emotion.Bored;
        if (Valence < -0.35) return Emotion.Sad;
        if (Valence > 0.45) return p.Playful > 0.5 ? Emotion.Playful : Emotion.Happy;
        if (Valence > 0.2) return Emotion.Happy;
        return Emotion.Neutral;
    }

    /// <summary>Resumen para el prompt de la IA.</summary>
    public string ToPrompt() => FormattableString.Invariant(
        $"Mood now: valence {Valence:0.00} (-1 sad ... 1 happy), irritation {Irritation:0.00}, boredom {Boredom:0.00}, arousal {Arousal:0.00}; the user has done nothing for {IdleSeconds:0} seconds.");
}
