// La ventana del avatar solo existe en Windows (se consulta tras comprobar que la hay).
#pragma warning disable CA1416
using Como.Settings;
using WolfGlue;
using WolfGlue.Native;

namespace Raven.App;

/// <summary>
/// Icono de Raven en la bandeja: la salvaguarda para entrar en la conversación, recolocar al avatar si se pierde
/// de pantalla, parar lo autónomo de golpe o salir. Cerrar la ventana de chat solo la oculta mientras haya icono.
/// </summary>
internal sealed class TrayHost
{
    private const string StartKey = "raven.start-hidden";
    private readonly GlueApp _app;
    private readonly ChatHost _chat;
    private readonly AvatarHost _avatar;
    private readonly AvatarBrain _brain;
    private readonly SettingsStore _store;

    public TrayHost(GlueApp app, ChatHost chat, AvatarHost avatar, AvatarBrain brain)
    {
        _app = app; _chat = chat; _avatar = avatar; _brain = brain; _store = chat.Store;
    }

    /// <summary>Arrancar solo con el avatar (el chat queda en la bandeja). Sin bandeja disponible se ignora.</summary>
    public static bool StartHidden(SettingsStore store) => store.Get(StartKey) == "1";
    public static void SetStartHidden(SettingsStore store, bool on) => store.Set(StartKey, on ? "1" : "0");

    /// <summary>Pone el icono y engancha el cierre de la ventana principal. Devuelve false si no hay bandeja.</summary>
    public bool Install()
    {
        if (!_app.Native.Tray.Available) return false;
        bool es = _chat.Spanish;
        var tray = new GlueTray
        {
            Tooltip = "Raven",
            Menu =
            [
                new() { Id = "chat", Text = es ? "Abrir el chat" : "Open chat", Default = true },
                new() { Id = "avatar", Text = es ? "Mostrar el avatar" : "Show avatar" },
                new() { Id = "bring", Text = es ? "Traer el avatar a la pantalla" : "Bring avatar to screen" },
                new() { Type = "separator" },
                new() { Id = "pause", Text = es ? "Pausar pensamientos y guiones" : "Pause thoughts and scripts" },
                new() { Type = "separator" },
                new() { Id = "quit", Text = es ? "Salir" : "Quit" },
            ],
        };
        _app.Native.Tray.SetAsync(tray);
        _app.Native.Tray.Click += OnClick;
        if (ChatWindow.Main is { } w) HookClose(w);
        return true;
    }

    /// <summary>Cerrar la ventana de chat la oculta; solo «Salir» termina Raven.</summary>
    public void HookClose(GlueWindow w) =>
        w.Closing += (_, e) => { if (!_quitting) { e.Cancel = true; w.Hide(); } };

    private bool _quitting;

    private void OnClick(string id)
    {
        switch (id)
        {
            case "chat":
                if (ChatWindow.Main is { IsClosed: false } m) { m.Restore(); m.Show(); m.Focus(); }
                break;
            case "avatar":
                _avatar.SetOpen(true);
                _app.Emit("raven.avatar", _avatar.State());
                break;
            case "bring":
                if (_avatar.Window?.IsOpen != true) _avatar.SetOpen(true);
                _avatar.BringToScreen();
                _app.Emit("raven.avatar", _avatar.State());
                break;
            case "pause":
                _brain.Paused = !_brain.Paused;
                _ = _app.Native.Tray.UpdateAsync("pause", new GlueTrayItemChanges { Checked = _brain.Paused });
                break;
            case "quit":
                _quitting = true;
                _app.Quit(0);
                break;
        }
    }
}

/// <summary>La ventana del chat. Existe aunque no se haya mostrado todavía (arranque solo con avatar), cosa que <c>app.MainWindow</c> no cubre.</summary>
internal static class ChatWindow
{
    public static GlueWindow? Main { get; set; }
}
