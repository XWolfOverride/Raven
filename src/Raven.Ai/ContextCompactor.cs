using System.Text;
using Como.Chat;
using Raven.Context;

namespace Raven.Ai;

/// <summary>Resultado de una pasada de compactación.</summary>
public sealed record CompactionResult(ApplyResult? Applied, string? Error, int Attempts)
{
    public bool Changed => Applied is { Ok: true } a && a.TokensSaved != 0;
}

/// <summary>
/// Pasada de compactación aparte: una petición corta al modelo cuya única tarea es proponer órdenes de contexto.
/// Para modelos pequeños que no compactan por su cuenta mientras conversan: hacen una sola cosa por petición.
/// La respuesta es solo JSON (se extrae aunque venga con prosa o vallas de código).
/// </summary>
public static class ContextCompactor
{
    public const string SystemPrompt = """
        You maintain the context of a conversation so that it stays short. You will receive the conversation as
        a list of sections. Each section starts with a header such as [#14 user], [#15 assistant] or
        [#8 summary]. The number is the section id.

        Decide whether some sections can be compacted. Compact ONLY what is clearly finished and no longer needed
        word by word:
        - A side discussion that is over (the conversation went back to the main subject): replace all its sections
          with ONE short, self-contained summary with the conclusions, decisions, facts and open questions.
        - A very long section whose content can be said in less: rewrite it.
        - Failed attempts, noise or repeated content: drop it.
        Always compact WHOLE exchanges: when you replace or drop an answer, include the user question it answers
        (and the other way round), so that no question is left without its answer. Earlier [summary] sections that
        belong to the same finished topic go in the same replace, so there is never more than one summary per topic.
        Compact side discussions that are finished; do NOT compact the main subject of the conversation (what the user
        is building or working on) or anything still being discussed, and never the most recent sections.
        If in doubt, do nothing.

        Reply with ONLY a JSON object, no explanations and no code fences:
        {"context":[ ...commands... ]}
        or {"context":[]} when nothing should change. Commands:
        {"op":"replace","ids":[3,4],"with":[{"text":"..."}]}
        {"op":"rewrite","id":12,"text":"..."}
        {"op":"drop","ids":[7]}
        Write summaries in the same language as the conversation. You cannot touch the last user section.
        """;

    private static IEnumerable<int> TouchedIds(IEnumerable<ContextCommand> commands) => commands.SelectMany(c => c switch
    {
        ReplaceCommand r => r.Ids,
        RewriteCommand w => [w.Id],
        DropCommand d => d.Ids,
        _ => [],
    });

    /// <summary>Hace la pasada y aplica las órdenes. Con un error de las órdenes reintenta una vez diciéndoselo al modelo.</summary>
    public static async Task<CompactionResult> RunAsync(
        ConversationContext context, IChatClient client, int maxAttempts = 2, int keepRecent = 2, CancellationToken ct = default)
    {
        var transcript = string.Join("\n\n", context.Active.Select(ContextRenderer.Format));
        var request = new ChatRequest(SystemPrompt, []);
        var messages = new List<ChatMessage>
        {
            new(ChatRole.User, "Conversation:\n\n" + transcript + "\n\nReply with the JSON object."),
        };

        // Lo más reciente no se compacta aunque la IA lo pida: un modelo pequeño tiende a resumir lo que aún está vivo.
        var recent = context.Active.TakeLast(Math.Max(0, keepRecent)).Select(s => s.Id).ToHashSet();

        string? lastError = null;
        for (int attempt = 1; attempt <= Math.Max(1, maxAttempts); attempt++)
        {
            var text = new StringBuilder();
            var turn = await client.ChatAsync(messages, request, t => text.Append(t), null, ct);
            var answer = text.Length > 0 ? text.ToString() : turn.Text;

            var json = ContextJson.ExtractObject(answer);
            string? error = null;
            if (json is null) error = "your reply did not contain a JSON object";
            else if (!ContextCommandParser.TryParse(json, out var commands, out var parseError)) error = parseError;
            else
            {
                // La pasada solo compacta: fijar secciones es decisión del usuario (un modelo pequeño lo usa mal).
                commands = commands.Where(c => c is not PinCommand).ToList();
                if (commands.Count == 0) return new CompactionResult(null, null, attempt);
                var tooRecent = TouchedIds(commands).Intersect(recent).OrderBy(i => i).ToList();
                if (tooRecent.Count > 0)
                    error = $"sections {string.Join(", ", tooRecent.Select(i => "#" + i))} are too recent to compact";
                else
                {
                    var result = context.Apply(commands);
                    if (result.Ok) return new CompactionResult(result, null, attempt);
                    error = string.Join("; ", result.Errors);
                }
            }

            lastError = error;
            messages.Add(new ChatMessage(ChatRole.Assistant, answer.Trim().Length > 0 ? answer : "(no reply)"));
            messages.Add(new ChatMessage(ChatRole.User,
                $"That did not work: {error}. Nothing was applied. Reply again with ONLY the JSON object."));
        }
        return new CompactionResult(null, lastError, Math.Max(1, maxAttempts));
    }
}
