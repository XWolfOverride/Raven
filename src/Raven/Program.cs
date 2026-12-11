using WolfGlue;
using WolfGlue.Bridge;
using WolfGlue.Content;

namespace Raven.App;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var app = new GlueApp(new GlueAppOptions
        {
            AppId = "Raven",
#if DEBUG
            DevTools = true,
#endif
        });
        app.Bridge.UseJson(RavenJson.Default);
        app.Content = new EmbeddedContent(typeof(Program).Assembly);

        var host = new ChatHost(app);
        using var avatar = new AvatarHost(app, host.Store);
        host.SpeakingChanged = avatar.Speaking;
        using var brain = new AvatarBrain(app, host, avatar);
        avatar.BubbleClicked = brain.BubbleClicked;
        brain.Attach(avatar);
        app.Bridge.Register(new RavenService(host, avatar, brain));
#if DEBUG
        // Tipos TypeScript de glue.services para el editor (solo al depurar, desde la carpeta del proyecto)
        if (Directory.Exists("web")) GlueServicesTypeScript.Write("web/glue-services.d.ts");
#endif

        var main = app.CreateWindow(new GlueWindowOptions { Title = "Raven", Width = 980, Height = 720, MinWidth = 520, MinHeight = 420 });
        ChatWindow.Main = main;
        // Con bandeja, cerrar el chat solo lo oculta y se puede arrancar solo con el avatar.
        bool tray = new TrayHost(app, host, avatar, brain).Install();
        bool hidden = tray && TrayHost.StartHidden(host.Store);
        if (!hidden) main.Show();
        avatar.AutoStart(hidden);
        return app.Run();
    }
}
