// Sonda de consola: una conversación guiada de Raven.Ai contra una IA real compatible con OpenAI (Jan, llama.cpp...).
// Uso: raven-probe <base-url con /v1> <modelo> [inline|pass|both]
using Como.Chat;
using Como.Connectors;
using Como.Settings;
using Raven.Ai;
using Raven.Context;

if (args.Length < 2)
{
    Console.WriteLine("Uso: raven-probe <base-url con /v1> <modelo> [inline|pass|both]");
    return 1;
}

var mode = args.Length > 2 ? args[2] : "pass";
var settings = new MapSettings(new Dictionary<string, string>
{
    ["openai.base-url"] = args[0],
    ["openai.model"] = args[1],
    ["openai.api-key"] = "local",
    ["openai.reasoning-effort"] = "",
});
var connector = ConnectorRegistry.Find("openai")!;
IChatClient client = new OpenAiChat(connector, settings);

var options = new ChatSessionOptions
{
    InlineCommands = mode is "inline" or "both",
    CompactionPass = mode is "pass" or "both",
    CompactionMinTokens = 150,
};
var ctx = new ConversationContext();
var session = new ChatSession(ctx, client, "Eres un asistente conciso. Responde en español.", options);
Console.WriteLine($"Modo: {mode}  modelo: {args[1]}");

string[] turns =
[
    "Estoy haciendo una app de notas llamada Xnotas. Dime en dos frases qué debería tener.",
    "Antes de seguir: ¿puedo publicarla con licencia MIT si uso una biblioteca con licencia Apache 2.0? Explícamelo con detalle.",
    "¿Y si en cambio la biblioteca fuera GPL v2? Dame también los riesgos.",
    "Vale, gracias, ya lo tengo claro. Volvamos a la app: ¿qué tablas necesita la base de datos?",
    "Añade soporte para etiquetas.",
];

foreach (var t in turns)
{
    Console.WriteLine($"\n=== USUARIO: {t}");
    var started = DateTime.Now;
    var r = await session.SendAsync(t, _ => { });
    Console.WriteLine($"--- IA ({(DateTime.Now - started).TotalSeconds:F0} s): {Short(r.Text, 300)}");
    if (r.Errors.Count > 0) Console.WriteLine("    errores: " + string.Join(" | ", r.Errors));
    if (r.Compaction is { } c)
        Console.WriteLine($"    pasada: intentos={c.Attempts} cambió={c.Changed} ahorro={c.Applied?.TokensSaved} error={c.Error}");
    Console.WriteLine($"    contexto activo ~{ctx.ActiveTokens} tokens:");
    foreach (var s in ctx.Active) Console.WriteLine("      " + Short(ContextRenderer.Format(s), 110));
}
return 0;

static string Short(string s, int max)
{
    s = s.Replace("\n", " ");
    return s.Length <= max ? s : s[..max] + "…";
}

sealed class MapSettings(Dictionary<string, string> map) : ISettings
{
    public string? Get(string key) => map.GetValueOrDefault(key);
}
