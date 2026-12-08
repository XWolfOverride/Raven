using WolfGlue.Bridge;

namespace Raven.App;

/// <summary>Lo que la interfaz puede llamar: <c>glue.services.raven.*</c>.</summary>
[GlueService]
public sealed class RavenService
{
    private readonly ChatHost _host;
    private readonly AvatarHost _avatar;
    private readonly AvatarBrain _brain;

    internal RavenService(ChatHost host, AvatarHost avatar, AvatarBrain brain) { _host = host; _avatar = avatar; _brain = brain; }

    public StateDto GetState() => _host.State();

    /// <summary>Envía un mensaje; el texto llega en el evento <c>raven.delta</c> y devuelve el estado final.</summary>
    public Task<StateDto> SendAsync(string text) => _host.SendAsync(text);

    public void Stop() => _host.Stop();

    public StateDto Restore(int id) => _host.Restore(id);

    public StateDto Undo() => _host.Undo();

    public StateDto Pin(int id, bool pinned) => _host.Pin(id, pinned);

    public StateDto Reset() => _host.Reset();

    public SettingsDto GetSettings() => _host.GetSettings();

    public void SaveSettings(SettingsDto settings) => _host.SaveSettings(settings);

    public ConnectorInfoDto[] Connectors() => _host.Connectors();

    public Task<string[]> ListModelsAsync() => _host.ListModelsAsync();

    public AvatarStateDto AvatarState() => _avatar.State();

    public AvatarStateDto AvatarSetOpen(bool open) => _avatar.SetOpen(open);

    public AvatarStateDto AvatarSetPath(string path) => _avatar.SetPath(path);

    public BehaviorDto GetBehavior() => _brain.Get();

    public BehaviorDto SaveBehavior(BehaviorDto b) { _brain.Save(b); return _brain.Get(); }

    /// <summary>Fuerza un pensamiento ahora (prueba); no altera el reloj de los siguientes.</summary>
    public void ThinkNow() => _brain.ThinkNow();
}
