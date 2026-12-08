namespace Raven.Behavior.Script;

/// <summary>Lo que el guion puede pedir al avatar. Los métodos no deben bloquear.</summary>
public interface IScriptHost
{
    void Say(string text);
    void SetEmotion(Emotion emotion);
    void Play(string animation);
    void AskAi(string prompt);
    void Remember(string text);
    void DelayThoughts(TimeSpan time);
    /// <summary>Muestra una pregunta con botones; <paramref name="answer"/> se llama una vez con la opción o el texto propio (o null si se ignora).</summary>
    void Ask(string question, IReadOnlyList<string> options, bool allowCustom, Action<string?> answer);
}

/// <summary>
/// Ejecuta un guion sin llamar a la IA: dispara reglas por evento, avanza las secuencias con sus esperas y aplica los
/// topes (enfriamiento mínimo, separación entre frases, secuencias a la vez). El reloj lo pone quien llama.
/// </summary>
public sealed class ScriptRunner
{
    private sealed class Track
    {
        public required string Name; public required IReadOnlyList<Step> Steps;
        public int Index; public DateTimeOffset ResumeAt; public bool Asking; public DateTimeOffset AskDeadline;
        public string? Answer; public bool Answered;
    }

    private readonly object _sync = new();
    private readonly IScriptHost _host;
    private readonly ScriptLimits _limits;
    private readonly List<Track> _tracks = [];
    private readonly Dictionary<int, DateTimeOffset> _lastFire = [];
    private readonly Dictionary<int, bool> _edge = [];
    private BehaviorScript _script = BehaviorScript.Empty;
    private DateTimeOffset _lastSay = DateTimeOffset.MinValue;
    private string _lastAnswer = "";

    public ScriptRunner(IScriptHost host, ScriptLimits? limits = null) { _host = host; _limits = limits ?? new ScriptLimits(); }

    public BehaviorScript Script => _script;
    public int Running { get { lock (_sync) return _tracks.Count; } }

    /// <summary>Instala un guion nuevo (sustituye al anterior y corta lo que estuviera en marcha) y arranca su bloque <c>now</c>.</summary>
    public void Load(BehaviorScript script, DateTimeOffset now)
    {
        lock (_sync)
        {
            _script = script; _tracks.Clear(); _lastFire.Clear(); _edge.Clear();
            if (script.Now.Count > 0) _tracks.Add(new Track { Name = "now", Steps = script.Now, ResumeAt = now });
        }
    }

    public void Fire(ScriptEvent ev, DateTimeOffset now)
    {
        lock (_sync)
            for (int i = 0; i < _script.Rules.Count; i++)
                if (_script.Rules[i].Event == ev) Trigger(i, now);
    }

    /// <summary>Avanza el reloj: eventos por tiempo o posición y secuencias en marcha.</summary>
    /// <param name="cursorDistance">Distancia del ratón al avatar en píxeles (NaN si no se sabe).</param>
    /// <param name="idleSeconds">Segundos sin que el usuario haga nada.</param>
    public void Tick(DateTimeOffset now, double cursorDistance = double.NaN, double idleSeconds = 0)
    {
        lock (_sync)
        {
            for (int i = 0; i < _script.Rules.Count; i++)
            {
                var r = _script.Rules[i];
                switch (r.Event)
                {
                    case ScriptEvent.Every:
                        if (!_lastFire.TryGetValue(i, out var last)) _lastFire[i] = now;
                        else if (now - last >= TimeSpan.FromSeconds(r.Arg)) Trigger(i, now);
                        break;
                    case ScriptEvent.Idle:
                        // una vez por periodo de inactividad: se rearma cuando el usuario vuelve
                        if (idleSeconds >= r.Arg && !_edge.GetValueOrDefault(i)) { _edge[i] = true; Trigger(i, now); }
                        else if (idleSeconds < r.Arg) _edge[i] = false;
                        break;
                    case ScriptEvent.CursorNear when !double.IsNaN(cursorDistance):
                        if (cursorDistance <= r.Arg && !_edge.GetValueOrDefault(i)) { _edge[i] = true; Trigger(i, now); }
                        else if (cursorDistance > r.Arg * 1.2) _edge[i] = false;     // histéresis
                        break;
                    case ScriptEvent.CursorFar when !double.IsNaN(cursorDistance):
                        if (cursorDistance >= r.Arg && !_edge.GetValueOrDefault(i)) { _edge[i] = true; Trigger(i, now); }
                        else if (cursorDistance < r.Arg * 0.8) _edge[i] = false;
                        break;
                }
            }
            foreach (var t in _tracks.ToArray()) Advance(t, now);
            _tracks.RemoveAll(t => t.Index >= t.Steps.Count && !t.Asking);
        }
    }

    private void Trigger(int ruleIndex, DateTimeOffset now)
    {
        var r = _script.Rules[ruleIndex];
        if (_lastFire.TryGetValue(ruleIndex, out var last) && now - last < r.Cooldown) return;
        if (_tracks.Count >= _limits.MaxTracks || r.Steps.Count == 0) return;
        string name = "rule" + ruleIndex;
        if (_tracks.Any(t => t.Name == name)) return;
        _lastFire[ruleIndex] = now;
        _tracks.Add(new Track { Name = name, Steps = r.Steps, ResumeAt = now });
    }

    private void Advance(Track t, DateTimeOffset now)
    {
        while (t.Index < t.Steps.Count)
        {
            if (t.Asking)
            {
                if (!t.Answered && now < t.AskDeadline) return;
                t.Asking = false; _lastAnswer = t.Answer ?? ""; t.Answered = false;
                continue;
            }
            if (now < t.ResumeAt) return;
            var step = t.Steps[t.Index];
            switch (step)
            {
                case SayStep s:
                    var gap = _lastSay + _limits.MinSayGap - now;
                    if (gap > TimeSpan.Zero) { t.ResumeAt = now + gap; return; }     // nunca dos frases pegadas
                    _host.Say(Fill(s.Text)); _lastSay = now; break;
                case EmotionStep e: _host.SetEmotion(e.Emotion); break;
                case PlayStep p: _host.Play(p.Animation); break;
                case WaitStep w: t.Index++; t.ResumeAt = now + w.Time; return;
                case AskAiStep a: _host.AskAi(Fill(a.Prompt)); break;
                case RememberStep m: _host.Remember(Fill(m.Text)); break;
                case DelayThoughtsStep d: _host.DelayThoughts(d.Time); break;
                case AskStep q:
                    t.Asking = true; t.Answered = false; t.Answer = null; t.AskDeadline = now + _limits.AskTimeout;
                    t.Index++;
                    var track = t;
                    _host.Ask(Fill(q.Question), q.Options, q.AllowCustom, ans => { lock (_sync) { track.Answer = ans; track.Answered = true; } });
                    continue;
            }
            t.Index++;
        }
    }

    /// <summary>La última respuesta a una pregunta se puede usar como {answer} en los textos que siguen.</summary>
    private string Fill(string text) => text.Replace("{answer}", _lastAnswer, StringComparison.OrdinalIgnoreCase);
}
