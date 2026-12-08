using System.Text;
using Como.Chat;
using Raven.Context;

namespace Raven.Ai;

public sealed record ChatSessionOptions
{
    /// <summary>Órdenes de contexto por herramienta (<c>true</c>) o por bloque <c>&lt;raven-context&gt;</c> (<c>false</c>).</summary>
    public bool UseTool { get; init; } = true;

    /// <summary>Peticiones máximas por mensaje del usuario (la primera + las de corrección o continuación).</summary>
    public int MaxRounds { get; init; } = 3;

    /// <summary>
    /// La IA recibe las cabeceras con ids y puede mandar órdenes de contexto en la propia conversación. Con <c>false</c>
    /// la conversación va limpia (sin ids ni herramienta) y solo compacta la pasada aparte (<see cref="CompactionPass"/>).
    /// </summary>
    public bool InlineCommands { get; init; } = true;

    /// <summary>Tras cada respuesta, una petición aparte pide a la IA órdenes de compactación (modelos pequeños).</summary>
    public bool CompactionPass { get; init; }

    /// <summary>La pasada solo se hace si el contexto activo supera estos tokens (estimados).</summary>
    public int CompactionMinTokens { get; init; } = 300;

    /// <summary>La pasada no toca las últimas N secciones activas (lo que aún está vivo en la conversación).</summary>
    public int CompactionKeepRecent { get; init; } = 2;
}

/// <summary>Lo que ha pasado al enviar un mensaje.</summary>
public sealed record SendResult(string Text, IReadOnlyList<ApplyResult> Applied, IReadOnlyList<string> Errors,
    CompactionResult? Compaction = null);

/// <summary>
/// Una conversación con una IA: mantiene el <see cref="ConversationContext"/>, arma cada petición desde sus secciones
/// activas y aplica las órdenes de contexto que la IA devuelva. No sabe de red: usa cualquier <see cref="IChatClient"/>.
/// Política de compactación actual: <c>eager</c> (se aplica al momento); la <c>economic</c> va después.
/// </summary>
public sealed class ChatSession
{
    private readonly IChatClient _client;
    private readonly string _systemPrompt;
    private readonly ChatSessionOptions _options;

    public ConversationContext Context { get; }

    /// <summary>Avisa de las fases: <c>answered</c> (la respuesta ya está en el contexto) y <c>compacting</c> (empieza la pasada).</summary>
    public event Action<string>? PhaseChanged;

    public ChatSession(ConversationContext context, IChatClient client, string systemPrompt, ChatSessionOptions? options = null)
    {
        Context = context;
        _client = client;
        _options = options ?? new ChatSessionOptions();
        _systemPrompt = _options.InlineCommands
            ? systemPrompt.TrimEnd() + "\n\n" + (_options.UseTool ? ContextPrompt.ForTool : ContextPrompt.ForBlock)
            : systemPrompt;
    }

    public async Task<SendResult> SendAsync(string userText, Action<string> onText, CancellationToken ct = default)
    {
        var userSection = Context.Add(SectionRole.User, userText);
        try
        {
            return await SendCoreAsync(userSection, onText, ct);
        }
        catch
        {
            // La petición falló o se canceló: el mensaje no queda en el contexto (la interfaz lo devuelve al cuadro de texto).
            Context.RemoveLast(userSection.Id);
            throw;
        }
    }

    private async Task<SendResult> SendCoreAsync(Section userSection, Action<string> onText, CancellationToken ct)
    {
        bool tool = _options.InlineCommands && _options.UseTool;
        bool useBlock = _options.InlineCommands && !_options.UseTool;
        var tools = tool ? new[] { ContextTool.Spec } : [];
        var request = new ChatRequest(_systemPrompt, tools);

        var history = ContextRequestBuilder.Build(Context, _options.InlineCommands);
        var allText = new StringBuilder();
        var applied = new List<ApplyResult>();
        var errors = new List<string>();

        for (int round = 0; round < Math.Max(1, _options.MaxRounds); round++)
        {
            var filter = useBlock ? new ContextBlockFilter() : null;
            var roundText = new StringBuilder();
            void Emit(string t) { roundText.Append(t); onText(t); }

            var turn = await _client.ChatAsync(
                history, request, t => { if (filter is null) Emit(t); else filter.Feed(t, Emit); }, null, ct);
            filter?.Flush(Emit);

            var toolResults = new List<ToolResult>();
            var roundErrors = new List<string>();

            foreach (var call in turn.ToolCalls)
            {
                if (call.Name != ContextTool.Name)
                {
                    toolResults.Add(new ToolResult(call.Id, call.Name, "Unknown tool.", true));
                    roundErrors.Add($"Unknown tool \"{call.Name}\".");
                }
                else if (call.Error is not null)
                {
                    toolResults.Add(new ToolResult(call.Id, call.Name, call.Error, true));
                    roundErrors.Add(call.Error);
                }
                else
                {
                    var (ok, message) = Run(call.ArgumentsJson, applied);
                    toolResults.Add(new ToolResult(call.Id, call.Name, message, !ok));
                    if (!ok) roundErrors.Add(message);
                }
            }
            if (filter is not null)
            {
                foreach (var block in filter.Blocks)
                {
                    var (ok, message) = Run(block, applied);
                    if (!ok) roundErrors.Add(message);
                }
                if (filter.Unclosed) roundErrors.Add("The <raven-context> block was not closed, so it was ignored.");
            }

            allText.Append(roundText);
            errors.AddRange(roundErrors);

            bool failed = roundErrors.Count > 0;
            bool emptyAnswer = roundText.ToString().Trim().Length == 0;
            bool needsFollowUp = failed || (toolResults.Count > 0 && emptyAnswer);
            if (!needsFollowUp || round == _options.MaxRounds - 1) break;

            // Continuación: se informa a la IA del resultado para que corrija o escriba por fin la respuesta.
            history = ContextRequestBuilder.Build(Context, _options.InlineCommands);
            if (tool)
            {
                history.Add(new ChatMessage(ChatRole.Assistant, RawContentJson: turn.RawContentJson));
                history.Add(new ChatMessage(ChatRole.User, ToolResults: toolResults));
            }
            else
            {
                history.Add(new ChatMessage(ChatRole.Assistant, roundText.ToString()));
                history.Add(new ChatMessage(ChatRole.User,
                    failed ? "[client] " + string.Join(" ", roundErrors) + " Fix the commands or just answer."
                           : "[client] Context commands applied. Now write your answer to the user."));
            }
        }

        var text = StripHeader(allText.ToString()).Trim();
        if (text.Length > 0) Context.Add(SectionRole.Assistant, text);

        PhaseChanged?.Invoke("answered");
        CompactionResult? compaction = null;
        if (_options.CompactionPass && Context.ActiveTokens >= _options.CompactionMinTokens)
        {
            PhaseChanged?.Invoke("compacting");
            try
            {
                compaction = await ContextCompactor.RunAsync(Context, _client, keepRecent: _options.CompactionKeepRecent, ct: ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // La respuesta ya está dada: un fallo de la pasada no la pierde.
                compaction = new CompactionResult(null, e.Message, 0);
            }
        }
        return new SendResult(text, applied, errors, compaction);
    }

    private (bool Ok, string Message) Run(string json, List<ApplyResult> applied)
    {
        if (!ContextCommandParser.TryParse(json, out var commands, out var parseError))
            return (false, "Invalid context commands: " + parseError);
        var result = Context.Apply(commands);
        applied.Add(result);
        return result.Ok
            ? (true, $"ok: applied; active context is now about {result.TokensAfter} tokens (saved {result.TokensSaved}).")
            : (false, "None of the commands was applied: " + string.Join("; ", result.Errors));
    }

    /// <summary>Quita cabeceras <c>[#12 assistant]</c> que el modelo imite al principio de su respuesta.</summary>
    internal static string StripHeader(string text)
    {
        var s = text.TrimStart();
        while (s.StartsWith("[#", StringComparison.Ordinal))
        {
            int end = s.IndexOf(']');
            if (end < 0 || end > 80 || s[2..end].Any(c => c == '\n')) break;
            s = s[(end + 1)..].TrimStart();
        }
        return s;
    }
}
