// La ventana del avatar solo existe en Windows (se obtiene tras OperatingSystem.IsWindows()).
#pragma warning disable CA1416
using System.Globalization;
using Como.Settings;
using Raven.Ai;
using Raven.Behavior;
using Raven.Behavior.Script;
using WolfGlue;

namespace Raven.App;

/// <summary>
/// La vida interior del avatar: personalidad y ánimo, pensamientos a su ritmo cuando no pasa nada (el tiempo cuenta desde
/// que termina cada pensamiento), emoción en la cara, bocadillos de cómic y, si se pica, entrar en la ventana de chat.
/// </summary>
internal sealed class AvatarBrain : IDisposable, IScriptHost
{
    private sealed record Outgoing(string Text, IReadOnlyList<string>? Buttons, Action<int?>? Done);

    private readonly ScriptRunner _runner;
    private readonly Queue<Outgoing> _out = new();
    private readonly Queue<DateTimeOffset> _aiAsks = new();
    private Action<int?>? _askDone;                      // respuesta de la pregunta con botones que está en pantalla
    private string? _askQuestion;
    private string? _topic;                              // tema pedido por un guion (ask_ai)
    private const int MaxAiAsksPerHour = 6;
    private const string K = "raven.beh.";
    private readonly GlueApp _app;
    private readonly ChatHost _chat;
    private readonly AvatarHost _avatar;
    private readonly SettingsStore _store;
    private readonly Mood _mood = new();
    private readonly ThoughtScheduler _sched = new();
    private readonly ThoughtLog _log = new();
    private readonly CancellationTokenSource _stop = new();
    private DateTimeOffset _emotionUntil;
    private (string Text, double Urge, DateTimeOffset At)? _pending;   // bocadillo en pantalla sin contestar
    private volatile bool _thinkNow;

    public AvatarBrain(GlueApp app, ChatHost chat, AvatarHost avatar)
    {
        _app = app; _chat = chat; _avatar = avatar; _store = chat.Store;
        _chat.UserSpoke = () => { _mood.UserSpoke(Personality); _runner?.Fire(ScriptEvent.UserSpoke, DateTimeOffset.Now); };
        _runner = new ScriptRunner(this);
        // el guion guardado vuelve a su sitio, sin repetir el soliloquio de arranque
        var saved = ScriptParser.Parse(_store.Get(K + "script"));
        _runner.Load(saved with { Now = [] }, DateTimeOffset.Now);
        ApplySchedule();
        _ = Task.Run(LoopAsync);
    }

    public string ScriptText => _store.Get(K + "script") ?? "";

    public void ClearScript()
    {
        _store.Remove(K + "script");
        _runner.Load(BehaviorScript.Empty, DateTimeOffset.Now);
    }

    // ------------------------------------------------------------------ lo que el guion puede pedir (IScriptHost)

    public void Say(string text) { lock (_out) _out.Enqueue(new Outgoing(text, null, null)); }

    public void SetEmotion(Emotion emotion)
    {
        _avatar.Window?.SetEmotion(Emotions.Name(emotion));
        _emotionUntil = DateTimeOffset.Now.AddSeconds(10);
    }

    public void Play(string animation) { /* las animaciones propias llegan en M2 */ }

    public void AskAi(string prompt)
    {
        var now = DateTimeOffset.Now;
        lock (_aiAsks)
        {
            while (_aiAsks.Count > 0 && now - _aiAsks.Peek() > TimeSpan.FromHours(1)) _aiAsks.Dequeue();
            if (_aiAsks.Count >= MaxAiAsksPerHour) return;          // tope por hora: un guion no puede agotar la IA
            _aiAsks.Enqueue(now);
        }
        _topic = prompt;
        _thinkNow = true;
    }

    public void Remember(string text) => _app.Invoke(() => _chat.AddAvatarLine(text, "avatar-thoughts"));

    public void DelayThoughts(TimeSpan time) => _sched.Postpone(time, DateTimeOffset.Now);

    public void Ask(string question, IReadOnlyList<string> options, bool allowCustom, Action<string?> answer)
    {
        var buttons = new List<string>(options);
        if (allowCustom) buttons.Add(_chat.Spanish ? "Otra respuesta…" : "Something else…");
        lock (_out)
            _out.Enqueue(new Outgoing(question, buttons, i =>
            {
                if (i is null) { answer(null); return; }
                if (i < options.Count)
                {
                    // la pregunta y la respuesta quedan en la conversación
                    _app.Invoke(() => { _chat.AddAvatarLine(question, "avatar"); _chat.AddUserLine(options[i.Value]); });
                    answer(options[i.Value]);
                }
                else { answer(""); EnterChat(question); }               // respuesta propia: la charla se abre con su pregunta
            }));
    }

    /// <summary>Saca de la cola el siguiente bocadillo cuando no hay otro en pantalla.</summary>
    private void FlushOutgoing(Avatar.AvatarWindow w)
    {
        if (w.BubbleVisible) return;
        Outgoing? next;
        lock (_out) next = _out.Count > 0 ? _out.Dequeue() : null;
        if (next is null) return;
        if (next.Buttons is { Count: > 0 })
        {
            _askDone = next.Done; _askQuestion = next.Text;
            w.Ask(next.Text, next.Buttons, (int)TimeSpan.FromMinutes(3).TotalMilliseconds);
        }
        else
        {
            _pending = (next.Text, 0.7, DateTimeOffset.Now);
            w.Say(next.Text, 7000 + next.Text.Length * 40);
        }
    }

    private void ChoiceMade(int i) { var d = _askDone; _askDone = null; d?.Invoke(i); }
    private void ChoiceDismissed() { var d = _askDone; _askDone = null; d?.Invoke(null); }

    // ------------------------------------------------------------------ ajustes

    public Personality Personality
    {
        get
        {
            var b = Personality.Balanced;
            double D(string k, double def) => double.TryParse(_store.Get(K + k), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : def;
            return new Personality(_store.Get(K + "name") ?? b.Name, D("playful", b.Playful), D("serious", b.Serious), D("temper", b.Temper),
                D("talkative", b.Talkative), D("mischief", b.Mischief), D("kindness", b.Kindness), _store.Get(K + "notes") ?? "").Clamp();
        }
    }

    private string Activity => _store.Get(K + "activity") is "serious" or "joking" ? _store.Get(K + "activity")! : "chatting";
    private bool ThoughtsOn => _store.Get(K + "thoughts") == "1";
    private int Secs(string key, int def) => int.TryParse(_store.Get(K + key), out var n) && n >= 0 ? n : def;

    private void ApplySchedule()
    {
        _sched.Min = TimeSpan.FromSeconds(Secs("min", 60));
        _sched.Max = TimeSpan.FromSeconds(Math.Max(Secs("min", 60), Secs("max", 180)));
        _sched.Enabled = ThoughtsOn;
    }

    public BehaviorDto Get() => new(ThoughtsOn, Secs("min", 60), Math.Max(Secs("min", 60), Secs("max", 180)), Personality.Name,
        Personality.Playful, Personality.Serious, Personality.Temper, Personality.Talkative, Personality.Mischief, Personality.Kindness,
        Personality.Notes, Activity, _store.Get(K + "gaze") != "off", _chat.ConnectorIsPaid,
        [.. _log.Recent(8).Select(t => $"{t.At.LocalDateTime:HH:mm:ss} [{t.Emotion.ToString().ToLowerInvariant()}] {t.Text}{(t.Say is null ? "" : "  — «" + t.Say + "»")}")],
        [.. Personality.Presets.Select(p => new PresetDto(p.Name, p.Playful, p.Serious, p.Temper, p.Talkative, p.Mischief, p.Kindness))], ScriptText, TrayHost.StartHidden(_store));

    public void Save(BehaviorDto d)
    {
        string F(double v) => Math.Clamp(v, 0, 1).ToString("0.00", CultureInfo.InvariantCulture);
        _store.Set(K + "thoughts", d.Thoughts ? "1" : "0");
        _store.Set(K + "min", Math.Max(1, d.MinSeconds).ToString());
        _store.Set(K + "max", Math.Max(d.MinSeconds, d.MaxSeconds).ToString());
        _store.Set(K + "name", string.IsNullOrWhiteSpace(d.Preset) ? "Personalizada" : d.Preset.Trim());
        _store.Set(K + "playful", F(d.Playful)); _store.Set(K + "serious", F(d.Serious)); _store.Set(K + "temper", F(d.Temper));
        _store.Set(K + "talkative", F(d.Talkative)); _store.Set(K + "mischief", F(d.Mischief)); _store.Set(K + "kindness", F(d.Kindness));
        if (string.IsNullOrWhiteSpace(d.Notes)) _store.Remove(K + "notes"); else _store.Set(K + "notes", d.Notes.Trim());
        _store.Set(K + "activity", d.Activity is "serious" or "joking" ? d.Activity : "chatting");
        _store.Set(K + "gaze", d.FollowCursor ? "cursor" : "off");
        TrayHost.SetStartHidden(_store, d.StartHidden);
        ApplySchedule();
        if (_avatar.Window is { } w) w.FollowCursor = d.FollowCursor;
        // guion escrito a mano (o borrado) desde los ajustes
        var script = (d.Script ?? "").Trim();
        if (script != ScriptText.Trim())
        {
            if (script.Length == 0) ClearScript();
            else { _store.Set(K + "script", script); _runner.Load(ScriptParser.Parse(script), DateTimeOffset.Now); }
        }
    }

    /// <summary>Interruptor de emergencia (bandeja): sin pensamientos, guiones ni bocadillos nuevos hasta reanudar.</summary>
    public bool Paused
    {
        get => _paused;
        set
        {
            _paused = value;
            if (value) { lock (_out) _out.Clear(); _runner.Load(BehaviorScript.Empty, DateTimeOffset.Now); }
            else _runner.Load(ScriptParser.Parse(ScriptText) with { Now = [] }, DateTimeOffset.Now);
        }
    }

    private volatile bool _paused;

    public void ThinkNow() => _thinkNow = true;

    /// <summary>Conecta los avisos de la ventana del avatar (pulsaciones y botones de opciones).</summary>
    public void Attach(AvatarHost host)
    {
        host.Poked = () => _runner.Fire(ScriptEvent.Clicked, DateTimeOffset.Now);
        host.ChoiceMade = ChoiceMade;
        host.ChoiceDismissed = ChoiceDismissed;
    }

    // ------------------------------------------------------------------ bucle

    private async Task LoopAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
              try
              {
                var w = _avatar.Window;
                if (w is not { IsOpen: true }) { _pending = null; continue; }
                w.FollowCursor = _store.Get(K + "gaze") != "off";
                var p = Personality;
                if (_paused) { _thinkNow = false; continue; }
                _mood.Tick(0.5, p);
                var now = DateTimeOffset.Now;
                if (now >= _emotionUntil) w.SetEmotion(_mood.Current(p).ToString().ToLowerInvariant());
                CheckIgnoredBubble(w, now);
                _runner.Tick(now, w.CursorDistance, _mood.IdleSeconds);
                FlushOutgoing(w);

                if (_sched.Running) continue;
                bool force = _thinkNow;
                if (!force && (!_sched.ShouldStart(now) || _chat.Busy || w.BubbleVisible)) continue;
                _thinkNow = false;
                if (_chat.Busy) continue;
                _sched.Begin();
                // el pensamiento corre aparte: mientras la IA tarda, el guion y la cara siguen vivos
                _ = Task.Run(async () =>
                {
                    try { await ThinkAsync(w, p); }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        // un pensamiento fallido no rompe nada; queda anotado para verlo en los ajustes
                        _log.Add(new Thought(DateTimeOffset.Now, "(error: " + e.Message + ")", Emotion.Neutral, null, null, false, 0));
                        _emotionUntil = default;
                    }
                    finally { _sched.End(DateTimeOffset.Now); }       // el plazo cuenta desde que termina
                });
              }
              catch (Exception e) when (e is not OperationCanceledException)
              {
                  // un fallo en un ciclo no puede parar la vida del avatar
                  _log.Add(new Thought(DateTimeOffset.Now, "(error interno: " + e.GetType().Name + ": " + e.Message + ")", Emotion.Neutral, null, null, false, 0));
              }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task ThinkAsync(Avatar.AvatarWindow w, Personality p)
    {
        w.SetEmotion("thinking");
        _emotionUntil = DateTimeOffset.Now.AddSeconds(30);
        var topic = _topic; _topic = null;
        var input = new ThoughtInput(p, _mood, ActivityText() + (topic is null ? "" : ". Right now you decided to think about: " + topic), _chat.Excerpt(),
            _log.Recent(5), "", [], DateTimeOffset.Now, string.IsNullOrWhiteSpace(ScriptText) ? null : ScriptText);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        cts.CancelAfter(TimeSpan.FromMinutes(2));
        var t = await ThoughtEngine.RunAsync(_chat.CreateClient(), input, 2, cts.Token);
        if (t is null) { _emotionUntil = default; return; }

        _log.Add(t);
        _mood.Nudge(t.Emotion);
        w.SetEmotion(t.Emotion.ToString().ToLowerInvariant());
        _emotionUntil = DateTimeOffset.Now.AddSeconds(8 + 8 * t.Urge);
        if (t.Remember) _app.Invoke(() => _chat.AddAvatarLine(t.Text, "avatar-thoughts"));
        if (t.Script is { } scriptText)
        {
            var parsed = ScriptParser.Parse(scriptText);
            if (!parsed.IsEmpty)
            {
                _store.Set(K + "script", scriptText);
                _runner.Load(parsed, DateTimeOffset.Now);
                _log.Add(new Thought(DateTimeOffset.Now, $"(nuevo guion: {parsed.Rules.Count} reglas{(parsed.Now.Count > 0 ? ", soliloquio" : "")}{(parsed.Errors.Count > 0 ? $", {parsed.Errors.Count} líneas ignoradas" : "")})",
                    t.Emotion, null, null, false, 0));
            }
        }
        _app.Emit("raven.behavior", Get());

        // dice en voz alta solo si le apetece: depende de las ganas de este pensamiento y de lo habladora que sea
        double threshold = 0.75 - 0.5 * p.Talkative + 0.2 * p.Serious;
        if (t.Say is { } say && t.Urge >= threshold && !w.BubbleVisible)
        {
            _pending = (say, t.Urge, DateTimeOffset.Now);
            w.Say(say, 9000 + say.Length * 40);
        }
    }

    private string ActivityText() => Activity switch
    {
        "serious" => "working seriously on something with her; keep distractions to a minimum",
        "joking" => "joking around and relaxing together",
        _ => "just chatting",
    };

    /// <summary>Un bocadillo que se apaga sin que nadie lo toque: si ella está picada o aburrida y tenía ganas, entra en el chat.</summary>
    private void CheckIgnoredBubble(Avatar.AvatarWindow w, DateTimeOffset now)
    {
        if (_pending is not { } pend || w.BubbleVisible || now - pend.At < TimeSpan.FromSeconds(2)) return;
        _pending = null;
        if ((_mood.Irritation > 0.3 || _mood.Boredom > 0.7) && pend.Urge >= 0.6) EnterChat(pend.Text);
    }

    public void BubbleClicked()
    {
        if (_pending is { } pend) { _pending = null; EnterChat(pend.Text); }
        else _app.Invoke(ShowChat);
    }

    private void EnterChat(string line) => _app.Invoke(() => { _chat.AddAvatarLine(line, "avatar"); ShowChat(); });

    private void ShowChat()
    {
        if (ChatWindow.Main is { IsClosed: false } m) { m.Restore(); m.Show(); m.Focus(); }
    }

    public void Dispose() => _stop.Cancel();
}
