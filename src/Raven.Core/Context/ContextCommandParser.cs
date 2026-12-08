using System.Text.Json;

namespace Raven.Context;

/// <summary>
/// Lee las órdenes de contexto que devuelve la IA: <c>{ "context": [ { "op": "replace", ... } ] }</c> o directamente la lista.
/// Sin reflexión (<see cref="JsonDocument"/>), compatible con AOT. Un JSON inválido no produce órdenes y se informa del error.
/// </summary>
public static class ContextCommandParser
{
    public static bool TryParse(string json, out IReadOnlyList<ContextCommand> commands, out string? error)
    {
        commands = [];
        error = null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                // Los modelos pequeños a veces devuelven una sola orden suelta, sin la envoltura "context".
                if (root.TryGetProperty("op", out _))
                {
                    var one = ParseOne(root, out var oneError);
                    if (one is null) { error = "orden 1: " + oneError; return false; }
                    commands = [one];
                    return true;
                }
                if (!root.TryGetProperty("context", out root)) { error = "falta la propiedad \"context\""; return false; }
            }
            if (root.ValueKind != JsonValueKind.Array) { error = "\"context\" debe ser una lista de órdenes"; return false; }

            var list = new List<ContextCommand>();
            int n = 0;
            foreach (var item in root.EnumerateArray())
            {
                n++;
                var cmd = ParseOne(item, out var e);
                if (cmd is null) { error = $"orden {n}: {e}"; return false; }
                list.Add(cmd);
            }
            commands = list;
            return true;
        }
        catch (JsonException ex)
        {
            error = "JSON no válido: " + ex.Message;
            return false;
        }
    }

    private static ContextCommand? ParseOne(JsonElement e, out string? error)
    {
        error = null;
        if (e.ValueKind != JsonValueKind.Object) { error = "no es un objeto"; return null; }
        var op = Str(e, "op");
        switch (op)
        {
            case "replace":
            {
                var ids = Ids(e, "ids");
                if (ids is null) { error = "replace: \"ids\" debe ser una lista de números"; return null; }
                if (!e.TryGetProperty("with", out var w) || w.ValueKind != JsonValueKind.Array)
                { error = "replace: \"with\" debe ser una lista de secciones"; return null; }
                var with = new List<NewSection>();
                foreach (var n in w.EnumerateArray())
                {
                    if (n.ValueKind == JsonValueKind.String) // atajo tolerado: "with":["texto"]
                    {
                        with.Add(new NewSection(n.GetString() ?? ""));
                        continue;
                    }
                    var text = n.ValueKind == JsonValueKind.Object ? Str(n, "text") : null;
                    if (text is null) { error = "replace: cada sección nueva necesita \"text\""; return null; }
                    SectionRole? role = Str(n, "role") switch
                    {
                        null or "summary" => SectionRole.Summary,
                        "assistant" => SectionRole.Assistant,
                        "user" => SectionRole.User,
                        _ => null,
                    };
                    if (role is null) { error = "replace: \"role\" debe ser summary, assistant o user"; return null; }
                    with.Add(new NewSection(text, role.Value, Str(n, "topic")));
                }
                return new ReplaceCommand(ids, with);
            }
            case "rewrite":
            {
                if (!e.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var i)) { error = "rewrite: falta \"id\""; return null; }
                var text = Str(e, "text");
                if (text is null) { error = "rewrite: falta \"text\""; return null; }
                return new RewriteCommand(i, text);
            }
            case "drop":
            {
                var ids = Ids(e, "ids");
                if (ids is null) { error = "drop: \"ids\" debe ser una lista de números"; return null; }
                return new DropCommand(ids);
            }
            case "pin" or "unpin":
            {
                var ids = Ids(e, "ids");
                if (ids is null) { error = $"{op}: \"ids\" debe ser una lista de números"; return null; }
                return new PinCommand(ids, op == "pin");
            }
            case "push_topic":
            {
                var t = Str(e, "topic");
                if (t is null) { error = "push_topic: falta \"topic\""; return null; }
                return new PushTopicCommand(t);
            }
            case "pop_topic":
            {
                var c = Str(e, "conclusion");
                if (c is null) { error = "pop_topic: falta \"conclusion\""; return null; }
                return new PopTopicCommand(c);
            }
            default:
                error = op is null ? "falta \"op\"" : $"orden desconocida \"{op}\"";
                return null;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<int>? Ids(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var list = new List<int>();
        foreach (var x in v.EnumerateArray())
        {
            if (x.ValueKind != JsonValueKind.Number || !x.TryGetInt32(out var i)) return null;
            list.Add(i);
        }
        return list;
    }
}
