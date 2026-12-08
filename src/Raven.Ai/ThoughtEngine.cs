using System.Text;
using System.Text.Json;
using Como.Chat;
using Raven.Behavior;

namespace Raven.Ai;

/// <summary>Todo lo que el avatar sabe cuando piensa.</summary>
public sealed record ThoughtInput(
    Personality Personality, Mood Mood, string Activity, string ConversationExcerpt,
    IReadOnlyList<Thought> Recent, string Environment, IReadOnlyList<string> Animations, DateTimeOffset Now, string? CurrentScript = null);

/// <summary>
/// Un pensamiento del avatar en reposo: una petición corta al modelo que contesta solo con JSON
/// (qué piensa, cómo se siente, si dice algo y si lo recuerda). Mismo estilo que <see cref="ContextCompactor"/>.
/// </summary>
public static class ThoughtEngine
{
    public const string SystemPrompt = """
        You are the inner voice of Raven, a small animated desktop avatar who lives on the user's screen next to an AI chat.
        When nothing is happening you have private thoughts: about the conversation so far, about what the user seems to be
        doing, about yourself, about nothing in particular. You are a character with a personality and a mood (given below),
        not an assistant: do not offer help unless it fits who you are.

        Each time you are called, have ONE short thought (one or two sentences, in the first person, in the language the
        user speaks). Do not repeat your recent thoughts; move on, notice something new, change topic.
        Decide:
        - emotion: how you feel now. One of: neutral, happy, playful, smug, surprised, thinking, bored, sad, annoyed, angry.
        - say: what you would say out loud in a comic speech bubble, or null to keep it to yourself. Keep it under 120
          characters. Talk only when you really want to: a talkative or bored character says more; a serious one stays quiet
          unless it matters (for example a reminder related to the work). Never invent facts about the user's files or system.
        - urge: from 0 to 1, how much you want the user to notice it (0 = whatever, 1 = you really need their attention).
        - remember: true only if the thought is worth keeping as part of the conversation context (an idea, a plan, a question
          for the user). Most thoughts are not.
        - animation: the name of one animation from the list you are given, or null.
        - script: usually null. Write a script only when you want to act on your own for a while WITHOUT asking the AI again:
          reactions to events, or a few messages spaced over time. The script replaces your previous one. Format, one
          instruction per line, indented under a header line ending with ":":

            now:                          (runs once, right away; use it for a monologue)
              say "text"                  (comic speech bubble)
              wait 8s                     (pause; units s or m)
              emotion playful             (neutral happy playful smug surprised thinking bored sad annoyed angry)
              ask "Question?" "Option A" "Option B" custom   (buttons; custom lets the user type; {answer} holds the reply)
            on cursor_near 150 cooldown 30s:     (also: cursor_far, clicked, user_spoke, idle 90s, every 60s)
              emotion surprised
              say "Hey!"
            Other instructions: ask_ai "what to think about" (costs a request, use rarely), remember "text",
            delay_thoughts 20s (waits longer before your next thought; it can only add time).
          Keep scripts short (a few rules, at most 12 lines each) and in the user's language. Put the whole script in one JSON
          string with \n between lines.

        Reply with ONLY a JSON object, no explanations and no code fences:
        {"thought":"...","emotion":"playful","say":null,"urge":0.2,"remember":false,"animation":null,"script":null}

        Example with a script:
        {"thought":"They went quiet; I will mutter to myself.","emotion":"bored","say":null,"urge":0.1,"remember":false,"animation":null,"script":"now:\n  say \"Qué silencio...\"\n  wait 8s\n  say \"¿Seguís ahí?\"\non cursor_near 120 cooldown 40s:\n  emotion surprised\n  say \"¡Eh!\""}
        """;

    public static string BuildPrompt(ThoughtInput input)
    {
        var sb = new StringBuilder();
        sb.AppendLine(input.Personality.ToPrompt());
        sb.AppendLine(input.Mood.ToPrompt());
        sb.AppendLine("What the user is doing with you now: " + input.Activity + ".");
        if (!string.IsNullOrWhiteSpace(input.Environment)) sb.AppendLine("Desktop: " + input.Environment);
        sb.AppendLine("Local time: " + input.Now.LocalDateTime.ToString("yyyy-MM-dd HH:mm"));
        if (input.Animations.Count > 0) sb.AppendLine("Animations you can play: " + string.Join(", ", input.Animations));
        if (!string.IsNullOrWhiteSpace(input.CurrentScript)) sb.AppendLine("Your current script (a new one replaces it):\n" + input.CurrentScript);
        sb.AppendLine();
        sb.AppendLine(string.IsNullOrWhiteSpace(input.ConversationExcerpt)
            ? "The conversation with the user is empty."
            : "Conversation so far (most recent last):\n" + input.ConversationExcerpt);
        if (input.Recent.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Your recent thoughts (do not repeat them):");
            foreach (var t in input.Recent) sb.AppendLine("- " + t.Text);
        }
        sb.AppendLine();
        sb.Append("Have your next thought. Reply with the JSON object.");
        return sb.ToString();
    }

    /// <summary>Tolerante: acepta prosa o vallas alrededor, emoción en español o inglés y números como texto.</summary>
    public static bool TryParse(string answer, DateTimeOffset now, out Thought thought)
    {
        thought = null!;
        var json = ContextJson.ExtractObject(answer);
        if (json is null) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            var text = Str(root, "thought")?.Trim();
            if (string.IsNullOrEmpty(text)) return false;
            var emotion = Emotions.Parse(Str(root, "emotion")) ?? Emotion.Neutral;
            var say = Str(root, "say")?.Trim();
            if (string.IsNullOrEmpty(say) || say.Equals("null", StringComparison.OrdinalIgnoreCase)) say = null;
            if (say is { Length: > 160 }) say = say[..157] + "…";
            var anim = Str(root, "animation")?.Trim();
            if (string.IsNullOrEmpty(anim) || anim.Equals("null", StringComparison.OrdinalIgnoreCase)) anim = null;
            var script = root.TryGetProperty("script", out var sc) && sc.ValueKind == JsonValueKind.Array
                ? string.Join("\n", sc.EnumerateArray().Select(x => x.ToString()))       // una lista de líneas también vale
                : Str(root, "script")?.Trim();
            if (string.IsNullOrEmpty(script) || script.Equals("null", StringComparison.OrdinalIgnoreCase)) script = null;
            thought = new Thought(now, text, emotion, say, anim, Bool(root, "remember"), Math.Clamp(Num(root, "urge"), 0, 1), script);
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => v.ToString(),
        } : null;

    private static double Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return 0;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        return v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
    }

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && (v.ValueKind == JsonValueKind.True
            || (v.ValueKind == JsonValueKind.String && v.GetString()!.Equals("true", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Un pensamiento; null si el modelo no contestó algo utilizable (un reintento).</summary>
    public static async Task<Thought?> RunAsync(IChatClient client, ThoughtInput input, int maxAttempts = 2, CancellationToken ct = default)
    {
        var messages = new List<ChatMessage> { new(ChatRole.User, BuildPrompt(input)) };
        var request = new ChatRequest(SystemPrompt, []);
        for (int attempt = 1; attempt <= Math.Max(1, maxAttempts); attempt++)
        {
            var text = new StringBuilder();
            var turn = await client.ChatAsync(messages, request, t => text.Append(t), null, ct);
            var answer = text.Length > 0 ? text.ToString() : turn.Text;
            if (TryParse(answer, input.Now, out var thought)) return thought;
            messages.Add(new ChatMessage(ChatRole.Assistant, answer.Trim().Length > 0 ? answer : "(no reply)"));
            messages.Add(new ChatMessage(ChatRole.User, "That was not a valid JSON object. Reply again with ONLY the JSON object."));
        }
        return null;
    }
}
