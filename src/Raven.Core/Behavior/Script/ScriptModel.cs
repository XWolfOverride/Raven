namespace Raven.Behavior.Script;

/// <summary>Cuándo se dispara una regla del guion.</summary>
public enum ScriptEvent { CursorNear, CursorFar, Idle, UserSpoke, Clicked, Every }

/// <summary>Un paso de una regla. Las únicas cosas que un guion puede hacer.</summary>
public abstract record Step;
public sealed record SayStep(string Text) : Step;
public sealed record EmotionStep(Emotion Emotion) : Step;
public sealed record PlayStep(string Animation) : Step;
public sealed record WaitStep(TimeSpan Time) : Step;
public sealed record AskAiStep(string Prompt) : Step;
public sealed record AskStep(string Question, IReadOnlyList<string> Options, bool AllowCustom) : Step;
public sealed record RememberStep(string Text) : Step;
public sealed record DelayThoughtsStep(TimeSpan Time) : Step;

/// <summary>Una regla: «cuando pase esto, haz esto», con un tiempo mínimo entre disparos.</summary>
public sealed record Rule(ScriptEvent Event, double Arg, TimeSpan Cooldown, IReadOnlyList<Step> Steps);

/// <summary>Un error de lectura: el guion sigue valiendo sin esa línea.</summary>
public sealed record ScriptError(int Line, string Message);

/// <summary>Guion completo: reglas por evento y un bloque <c>now</c> (soliloquio) que se ejecuta nada más cargarlo.</summary>
public sealed record BehaviorScript(IReadOnlyList<Rule> Rules, IReadOnlyList<Step> Now, IReadOnlyList<ScriptError> Errors)
{
    public static readonly BehaviorScript Empty = new([], [], []);
    public bool IsEmpty => Rules.Count == 0 && Now.Count == 0;
}

/// <summary>Topes que ningún guion puede superar.</summary>
public sealed record ScriptLimits
{
    public int MaxRules { get; init; } = 20;
    public int MaxStepsPerBlock { get; init; } = 12;
    public int MaxOptions { get; init; } = 4;
    public int MaxTextLength { get; init; } = 160;
    public TimeSpan MaxWait { get; init; } = TimeSpan.FromSeconds(60);
    public TimeSpan MinCooldown { get; init; } = TimeSpan.FromSeconds(5);
    public TimeSpan MinEvery { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan MinSayGap { get; init; } = TimeSpan.FromSeconds(3);
    public TimeSpan MaxDelayThoughts { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan AskTimeout { get; init; } = TimeSpan.FromMinutes(3);
    public int MaxTracks { get; init; } = 3;
}
