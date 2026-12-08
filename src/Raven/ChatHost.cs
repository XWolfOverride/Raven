using Como.Chat;
using Como.Connectors;
using Como.Settings;
using Raven.Ai;
using Raven.Context;
using WolfGlue;
using WolfGlue.Bridge;

namespace Raven.App;

/// <summary>
/// Una conversación de Raven: contexto, ajustes (el mismo almacén cifrado que usan <c>como</c> y <c>hazme</c>, con
/// claves propias <c>raven.*</c>) y envío de mensajes con la política de compactación elegida.
/// </summary>
internal sealed class ChatHost
{
    private const string SystemPrompt =
        "You are Raven, a helpful assistant. Answer in the language the user writes in. Be clear and concise.";

    private readonly GlueApp _app;
    // RAVEN_SETTINGS: otro fichero de ajustes (pruebas); por defecto, el almacén compartido con como y hazme.
    private readonly SettingsStore _store = new(Environment.GetEnvironmentVariable("RAVEN_SETTINGS") is { Length: > 0 } p ? p : null);
    private ConversationContext _context = new();
    private CancellationTokenSource? _cts;
    private string _phase = "";
    private string? _notice;

    public ChatHost(GlueApp app) => _app = app;

    internal SettingsStore Store => _store;
    /// <summary>true cuando empieza a llegar texto de la IA; false al terminar la respuesta.</summary>
    internal Action<bool>? SpeakingChanged { get; set; }

    public bool Busy { get; private set; }

    /// <summary>El usuario acaba de enviar un mensaje (el ánimo del avatar lo nota).</summary>
    internal Action? UserSpoke { get; set; }

    private readonly object _ctxLock = new();

    internal IChatClient CreateClient() => ChatClients.For(Connector, _store);

    /// <summary>true si el conector no es local: pensar gasta tokens de pago.</summary>
    internal bool ConnectorIsPaid
    {
        get
        {
            var url = KeyOf(Connector, "base-url");
            return !(url.Contains("localhost", StringComparison.OrdinalIgnoreCase) || url.Contains("127.0.0.1", StringComparison.Ordinal)
                || url.Contains("://10.", StringComparison.Ordinal) || url.Contains("://192.168.", StringComparison.Ordinal));
        }
    }

    /// <summary>Los últimos mensajes, recortados, para que el avatar piense sobre lo que se habla.</summary>
    internal string Excerpt(int last = 6)
    {
        lock (_ctxLock)
            return string.Join("\n", _context.Active.TakeLast(last).Select(s =>
                (s.Role == SectionRole.User ? "User: " : s.Role == SectionRole.Summary ? "Summary: " : "Assistant: ")
                + (s.Text.Length > 300 ? s.Text[..300] + "…" : s.Text)));
    }

    internal bool Spanish => System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es"
        || System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "es";

    /// <summary>Una respuesta del usuario dada con un botón del avatar.</summary>
    internal void AddUserLine(string text)
    {
        lock (_ctxLock) _context.Add(SectionRole.User, text);
        PushState();
    }

    /// <summary>Una frase del avatar (o un pensamiento que quiere conservar) entra en el contexto como sección propia.</summary>
    internal void AddAvatarLine(string text, string topic)
    {
        lock (_ctxLock)
        {
            // una conversación no puede empezar por la IA: sin turno de usuario previo, va como resumen
            bool hasUser = _context.Active.Any(s => s.Role == SectionRole.User);
            _context.Add(hasUser ? SectionRole.Assistant : SectionRole.Summary, text, topic);
        }
        PushState();
    }

    // ------------------------------------------------------------------ ajustes

    private IAiConnector Connector =>
        ConnectorRegistry.Find(_store.Get(KnownKeys.Connector) ?? ConnectorRegistry.DefaultConnectorId)
        ?? ConnectorRegistry.Find(ConnectorRegistry.DefaultConnectorId)!;

    private string Mode => _store.Get("raven.mode") is "inline" or "both" or "off" ? _store.Get("raven.mode")! : "pass";

    private int MinTokens => int.TryParse(_store.Get("raven.min-tokens"), out var n) && n >= 0 ? n : 300;

    private string KeyOf(IAiConnector c, string name) => c.Keys.FirstOrDefault(k => k.Name == name)?.Resolve(_store, c.Id) ?? "";

    public ConnectorInfoDto[] Connectors() =>
        [.. ConnectorRegistry.All.Select(c => new ConnectorInfoDto(c.Id, c.Keys.Any(k => k.Name == "base-url")))];

    public SettingsDto GetSettings()
    {
        var c = Connector;
        return new SettingsDto(c.Id, KeyOf(c, "model"), KeyOf(c, "base-url"), "", KeyOf(c, "api-key").Length > 0, Mode, MinTokens);
    }

    public void SaveSettings(SettingsDto s)
    {
        if (ConnectorRegistry.Find(s.Connector) is not { } c) throw new GlueException("Settings", $"Conector desconocido: {s.Connector}");
        _store.Set(KnownKeys.Connector, c.Id);
        Put($"{c.Id}.model", s.Model);
        if (c.Keys.Any(k => k.Name == "base-url")) Put($"{c.Id}.base-url", s.BaseUrl);
        if (!string.IsNullOrEmpty(s.ApiKey)) _store.Set($"{c.Id}.api-key", s.ApiKey);
        _store.Set("raven.mode", s.Mode is "inline" or "both" or "off" ? s.Mode : "pass");
        _store.Set("raven.min-tokens", Math.Max(0, s.MinTokens).ToString());
    }

    private void Put(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) _store.Remove(key); else _store.Set(key, value.Trim());
    }

    public async Task<string[]> ListModelsAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            return [.. await Connector.ListModelsAsync(_store, cts.Token)];
        }
        catch (Exception e) when (e is ConnectorException or HttpRequestException or TaskCanceledException or SettingsException)
        {
            throw new GlueException("Models", e.Message);
        }
    }

    // ------------------------------------------------------------------ estado

    public StateDto State()
    {
        var c = Connector;
        var sections = _context.All.Select(s => new SectionDto(
            s.Id, ContextRenderer.Role(s.Role), s.Text, s.Topic, s.State.ToString().ToLowerInvariant(), s.Pinned,
            s.ReplacedBy, s.Replaces?.ToArray())).ToArray();
        var notice = _notice;
        _notice = null;
        return new StateDto(sections, _context.ActiveTokens, _context.CanUndo, Busy, _phase, c.Id, KeyOf(c, "model"), Mode, notice);
    }

    private void PushState() => _app.Emit("raven.state", State());

    // ------------------------------------------------------------------ acciones

    public async Task<StateDto> SendAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return State();
        if (Busy) throw new GlueException("Busy", "Ya hay una respuesta en curso.");

        Busy = true;
        UserSpoke?.Invoke();
        _phase = "thinking";
        _cts = new CancellationTokenSource();
        try
        {
            var mode = Mode;
            var options = new ChatSessionOptions
            {
                InlineCommands = mode is "inline" or "both",
                CompactionPass = mode is "pass" or "both",
                CompactionMinTokens = MinTokens,
            };
            var session = new ChatSession(_context, ChatClients.For(Connector, _store), SystemPrompt, options);
            session.PhaseChanged += p =>
            {
                _phase = p == "answered" ? "" : p;
                PushState();
            };

            var result = await session.SendAsync(text, d => { SpeakingChanged?.Invoke(true); _app.Emit("raven.delta", d); }, _cts.Token);

            if (result.Compaction is { Changed: true, Applied: { } a })
                _notice = $"Contexto compactado: −{a.TokensSaved} tokens.";
            else if (result.Compaction?.Error is { } e && !e.Contains("too recent", StringComparison.Ordinal))
                _notice = "La compactación no se pudo aplicar: " + e;
            if (result.Errors.Count > 0) _notice = (_notice is null ? "" : _notice + " ") + string.Join(" ", result.Errors);
        }
        catch (OperationCanceledException)
        {
            throw new GlueException("Stopped", "Respuesta detenida.");
        }
        catch (Exception e) when (e is ConnectorException or HttpRequestException or SettingsException)
        {
            throw new GlueException("Chat", e.Message);
        }
        finally
        {
            Busy = false;
            SpeakingChanged?.Invoke(false);
            _phase = "";
            _cts?.Dispose();
            _cts = null;
        }
        return State();
    }

    public void Stop() => _cts?.Cancel();

    public StateDto Restore(int id)
    {
        if (!_context.Restore(id)) _notice = $"No se puede restaurar #{id}.";
        return State();
    }

    public StateDto Undo()
    {
        _notice = _context.Undo() ? "Cambio deshecho." : "Nada que deshacer.";
        return State();
    }

    public StateDto Pin(int id, bool pinned)
    {
        var r = _context.Apply([new PinCommand([id], pinned)]);
        if (!r.Ok) _notice = string.Join(" ", r.Errors);
        return State();
    }

    public StateDto Reset()
    {
        if (Busy) throw new GlueException("Busy", "Hay una respuesta en curso.");
        _context = new ConversationContext();
        return State();
    }
}
