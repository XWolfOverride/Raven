// _window solo existe en Windows (se crea tras OperatingSystem.IsWindows()).
#pragma warning disable CA1416
using System.Runtime.Versioning;
using Como.Settings;
using Raven.Avatar;
using WolfGlue;

namespace Raven.App;

/// <summary>Ventana del avatar sobre el escritorio: abrir/cerrar, qué modelo y reacción al chat.</summary>
internal sealed class AvatarHost : IDisposable
{
    private const string PathKey = "raven.avatar";
    private readonly GlueApp _app;
    private readonly SettingsStore _store;
    private AvatarWindow? _window;
    private string? _error;

    public AvatarHost(GlueApp app, SettingsStore store) { _app = app; _store = store; }

    public string Path => _store.Get(PathKey) ?? Environment.GetEnvironmentVariable("RAVEN_VRM") ?? "";

    public AvatarStateDto State() => new(_window?.IsOpen == true, Path, _error, OperatingSystem.IsWindows(), _window?.IsOpen == true ? _window.RendererName : "");

    private const string OpenKey = "raven.avatar.open";

    /// <summary>Al arrancar: vuelve a abrir el avatar si estaba abierto la última vez (o si se pide).</summary>
    public void AutoStart(bool force)
    {
        if (force || _store.Get(OpenKey) == "1") Open();
    }

    /// <summary>Lo trae a la esquina visible de la pantalla.</summary>
    public void BringToScreen() => _window?.BringToScreen();

    public AvatarStateDto SetOpen(bool open)
    {
        _store.Set(OpenKey, open ? "1" : "0");
        if (open) Open(); else Close();
        return State();
    }

    public AvatarStateDto SetPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) _store.Remove(PathKey); else _store.Set(PathKey, path.Trim().Trim('"'));
        if (_window?.IsOpen == true) { Close(); Open(); }
        return State();
    }

    internal AvatarWindow? Window => _window;
    internal Action? BubbleClicked { get; set; }
    internal Action? Poked { get; set; }
    internal Action<int>? ChoiceMade { get; set; }
    internal Action? ChoiceDismissed { get; set; }

    public void Speaking(bool on)
    {
        if (_window is { } w) w.Speaking = on;
    }

    private void Open()
    {
        if (!OperatingSystem.IsWindows()) { _error = "El avatar solo está disponible en Windows por ahora."; return; }
        if (_window?.IsOpen == true) return;
        _error = null;
        AvatarModel model;
        try
        {
            model = Path.Length > 0 ? GltfLoader.Load(Path) : Placeholder.Raven();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            _error = $"No se pudo cargar el avatar ({e.Message}); se usa el de reserva.";
            model = Placeholder.Raven();
        }
        StartWindow(model);
    }

    [SupportedOSPlatform("windows")]
    private void StartWindow(AvatarModel model)
    {
        bool es = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "es"
            || System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "es";
        var win = new AvatarWindow(model, openText: es ? "Abrir chat" : "Open chat", closeText: es ? "Ocultar avatar" : "Hide avatar");
        win.OpenRequested += () => _app.Invoke(() =>
        {
            if (ChatWindow.Main is { IsClosed: false } m) { m.Restore(); m.Show(); m.Focus(); }
        });
        win.BubbleClicked += () => BubbleClicked?.Invoke();
        win.Poked += () => Poked?.Invoke();
        win.HideRequested += () => _store.Set(OpenKey, "0");
        win.ChoiceMade += i => ChoiceMade?.Invoke(i);
        win.ChoiceDismissed += () => ChoiceDismissed?.Invoke();
        win.Closed += () => _app.Invoke(() => _app.Emit("raven.avatar", State()));
        _window = win;
        win.Show();
        if (win.RendererNote is { } note) _error = note;
    }

    private void Close()
    {
        _window?.Dispose();
        _window = null;
    }

    public void Dispose() => Close();
}
