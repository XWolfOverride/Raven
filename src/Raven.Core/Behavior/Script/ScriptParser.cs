using System.Globalization;
using System.Text;

namespace Raven.Behavior.Script;

/// <summary>
/// Lee el guion, un lenguaje de líneas pensado para modelos pequeños. Es tolerante (comillas de varios tipos, cercas de
/// código, mayúsculas, dos puntos opcionales) y nunca falla entero: una línea que no entiende se anota y se salta.
/// <code>
/// now:
///   say "Hola"
///   wait 5s
///   say "¿Qué haces?"
/// on cursor_near 150 cooldown 30s:
///   emotion surprised
///   say "¡Eh!"
/// </code>
/// </summary>
public static class ScriptParser
{
    private readonly record struct Tok(string Text, bool Quoted);

    public static BehaviorScript Parse(string? text, ScriptLimits? limits = null)
    {
        limits ??= new ScriptLimits();
        var errors = new List<ScriptError>();
        var rules = new List<Rule>();
        var now = new List<Step>();
        if (string.IsNullOrWhiteSpace(text)) return BehaviorScript.Empty;

        List<Step>? block = null;
        int lineNo = 0;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            lineNo++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//") || line.StartsWith("```")) continue;
            var toks = Tokenize(line);
            if (toks.Count == 0) continue;
            string head = toks[0].Text.ToLowerInvariant().TrimEnd(':');

            // ¿es una cabecera de bloque?
            if (head is "on" or "now" or "soliloquy" || EventOf(head) is not null)
            {
                if (TryHeader(toks, head, limits, errors, lineNo, out var rule, out var isNow))
                {
                    if (isNow) block = now;
                    else if (rule is not null)
                    {
                        if (rules.Count >= limits.MaxRules) { errors.Add(new(lineNo, "demasiadas reglas")); block = null; continue; }
                        var steps = new List<Step>();
                        rules.Add(rule with { Steps = steps });
                        block = steps;
                    }
                }
                else block = null;     // cabecera mala: se salta su bloque entero
                continue;
            }

            if (block is null) { errors.Add(new(lineNo, "acción fuera de un bloque")); continue; }
            if (block.Count >= limits.MaxStepsPerBlock) { errors.Add(new(lineNo, "demasiados pasos en el bloque")); continue; }
            var step = ParseStep(toks, head, limits, errors, lineNo);
            if (step is not null) block.Add(step);
        }
        return new BehaviorScript(rules, now, errors);
    }

    private static ScriptEvent? EventOf(string name) => name switch
    {
        "cursor_near" => ScriptEvent.CursorNear,
        "cursor_far" => ScriptEvent.CursorFar,
        "idle" => ScriptEvent.Idle,
        "user_spoke" => ScriptEvent.UserSpoke,
        "clicked" => ScriptEvent.Clicked,
        "every" => ScriptEvent.Every,
        _ => null,
    };

    private static bool TryHeader(List<Tok> toks, string head, ScriptLimits limits, List<ScriptError> errors, int line, out Rule? rule, out bool isNow)
    {
        rule = null; isNow = false;
        if (head is "now" or "soliloquy") { isNow = true; return true; }
        int i = 0;
        if (head == "on") i = 1;
        if (i >= toks.Count) { errors.Add(new(line, "falta el evento")); return false; }
        var evName = toks[i].Text.ToLowerInvariant().TrimEnd(':');
        if (EventOf(evName) is not { } ev)
        {
            if (head == "on") errors.Add(new(line, $"evento desconocido: {evName}"));
            return false;
        }
        i++;
        double arg = ev switch { ScriptEvent.CursorNear => 150, ScriptEvent.CursorFar => 400, _ => 0 };
        var cooldown = limits.MinCooldown;
        for (; i < toks.Count; i++)
        {
            var t = toks[i].Text.ToLowerInvariant().TrimEnd(':');
            if (t == "cooldown" && i + 1 < toks.Count && TryDuration(toks[i + 1].Text, out var cd)) { cooldown = cd; i++; }
            else if (ev is ScriptEvent.Idle or ScriptEvent.Every && TryDuration(toks[i].Text, out var d)) arg = d.TotalSeconds;
            else if (ev is ScriptEvent.CursorNear or ScriptEvent.CursorFar && TryNumber(t.Replace("px", ""), out var n)) arg = n;
        }
        if (ev is ScriptEvent.Idle or ScriptEvent.Every && arg <= 0) { errors.Add(new(line, $"{evName} necesita una duración")); return false; }
        if (ev == ScriptEvent.Every) arg = Math.Max(arg, limits.MinEvery.TotalSeconds);
        if (cooldown < limits.MinCooldown) cooldown = limits.MinCooldown;
        rule = new Rule(ev, arg, cooldown, []);
        return true;
    }

    private static Step? ParseStep(List<Tok> toks, string head, ScriptLimits limits, List<ScriptError> errors, int line)
    {
        string Text(int i) => i < toks.Count ? Clip(toks[i].Text, limits) : "";
        switch (head)
        {
            case "say" or "speak" or "decir":
                var said = string.Join(" ", toks.Skip(1).Select(t => t.Text)).Trim();
                if (said.Length == 0) { errors.Add(new(line, "say sin texto")); return null; }
                return new SayStep(Clip(said, limits));
            case "emotion" or "feel" or "emocion":
                if (toks.Count > 1 && Emotions.Parse(toks[1].Text) is { } e) return new EmotionStep(e);
                errors.Add(new(line, "emoción desconocida")); return null;
            case "play" or "animate" or "animacion":
                if (toks.Count > 1) return new PlayStep(toks[1].Text);
                errors.Add(new(line, "play sin nombre")); return null;
            case "wait" or "sleep" or "espera":
                if (toks.Count > 1 && TryDuration(toks[1].Text, out var w)) return new WaitStep(w > limits.MaxWait ? limits.MaxWait : w);
                errors.Add(new(line, "wait necesita una duración")); return null;
            case "ask_ai" or "askai" or "think":
                var prompt = string.Join(" ", toks.Skip(1).Select(t => t.Text)).Trim();
                if (prompt.Length == 0) { errors.Add(new(line, "ask_ai sin texto")); return null; }
                return new AskAiStep(Clip(prompt, limits));
            case "ask" or "choose" or "pregunta":
            {
                if (toks.Count < 2) { errors.Add(new(line, "ask sin pregunta")); return null; }
                var options = new List<string>(); bool custom = false;
                foreach (var t in toks.Skip(2))
                {
                    if (!t.Quoted && t.Text.Equals("custom", StringComparison.OrdinalIgnoreCase)) custom = true;
                    else if (options.Count < limits.MaxOptions) options.Add(Clip(t.Text, limits));
                }
                if (options.Count == 0 && !custom) { errors.Add(new(line, "ask sin opciones")); return null; }
                return new AskStep(Text(1), options, custom);
            }
            case "remember" or "recuerda":
                var mem = string.Join(" ", toks.Skip(1).Select(t => t.Text)).Trim();
                return mem.Length == 0 ? null : new RememberStep(Clip(mem, limits));
            case "delay_thoughts" or "delay":
                if (toks.Count > 1 && TryDuration(toks[1].Text, out var d))
                    return new DelayThoughtsStep(d > limits.MaxDelayThoughts ? limits.MaxDelayThoughts : d);
                errors.Add(new(line, "delay_thoughts necesita una duración")); return null;
            default:
                errors.Add(new(line, $"acción desconocida: {head}")); return null;
        }
    }

    private static string Clip(string s, ScriptLimits l) => s.Length > l.MaxTextLength ? s[..(l.MaxTextLength - 1)] + "…" : s;

    private static bool TryNumber(string s, out double n) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n);

    /// <summary>«10», «10s», «2m», «500ms», «1h»; sin unidad son segundos.</summary>
    public static bool TryDuration(string s, out TimeSpan t)
    {
        t = default;
        s = s.Trim().ToLowerInvariant().TrimEnd(':');
        double mult = 1;
        if (s.EndsWith("ms")) { mult = 0.001; s = s[..^2]; }
        else if (s.EndsWith('s')) s = s[..^1];
        else if (s.EndsWith('m')) { mult = 60; s = s[..^1]; }
        else if (s.EndsWith('h')) { mult = 3600; s = s[..^1]; }
        if (!TryNumber(s, out var n) || n < 0 || n > 86400) return false;
        t = TimeSpan.FromSeconds(n * mult);
        return true;
    }

    private static List<Tok> Tokenize(string line)
    {
        var list = new List<Tok>();
        var sb = new StringBuilder();
        char close = '\0'; bool quoted = false;
        static char CloserOf(char c) => c switch { '"' => '"', '\'' => '\'', '“' => '”', '«' => '»', '”' => '”', _ => '\0' };
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (close != '\0')
            {
                if (c == close || (close == '”' && c is '"' or '“')) { list.Add(new(sb.ToString(), true)); sb.Clear(); close = '\0'; quoted = false; }
                else sb.Append(c);
            }
            else if (CloserOf(c) is var cl && cl != '\0' && sb.Length == 0) { close = cl; quoted = true; }
            else if (char.IsWhiteSpace(c)) { if (sb.Length > 0) { list.Add(new(sb.ToString(), false)); sb.Clear(); } }
            else sb.Append(c);
        }
        if (sb.Length > 0) list.Add(new(sb.ToString(), quoted));
        return list;
    }
}
