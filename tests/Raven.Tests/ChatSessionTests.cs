using Como.Chat;
using Raven.Ai;
using Raven.Context;

namespace Raven.Tests;

/// <summary>IA de mentira: responde con turnos guiados y guarda lo que recibe.</summary>
internal sealed class FakeChat : IChatClient
{
    public delegate ChatTurn Script(IReadOnlyList<ChatMessage> history, ChatRequest request, Action<string> onText);

    private readonly Queue<Script> _script = new();
    public List<(IReadOnlyList<ChatMessage> History, ChatRequest Request)> Calls { get; } = [];

    public FakeChat Then(Script s) { _script.Enqueue(s); return this; }

    public FakeChat Say(string text, params ToolCall[] calls) =>
        Then((_, _, onText) => { onText(text); return new ChatTurn(text, calls, "[\"raw\"]"); });

    /// <summary>Entrega el texto en trozos de <paramref name="size"/> caracteres (para probar el streaming).</summary>
    public FakeChat SayChunked(string text, int size) =>
        Then((_, _, onText) =>
        {
            for (int i = 0; i < text.Length; i += size) onText(text.Substring(i, Math.Min(size, text.Length - i)));
            return new ChatTurn(text, [], "[]");
        });

    public Task<ChatTurn> ChatAsync(IReadOnlyList<ChatMessage> history, ChatRequest request, Action<string> onText,
        Action<string>? onThinking, CancellationToken ct)
    {
        Calls.Add((history.ToList(), request));
        return Task.FromResult(_script.Dequeue()(history, request, onText));
    }
}

public class ChatSessionTests
{
    private static ToolCall Ctx(string json) => ToolCall.Create("c1", "context", json);

    private static ConversationContext Seeded()
    {
        var c = new ConversationContext();
        c.Add(SectionRole.User, "Seguimos con el proyecto");                 // 1
        c.Add(SectionRole.Assistant, "Vale");                                // 2
        c.Add(SectionRole.User, "¿Puedo publicarlo con MIT?");               // 3
        c.Add(SectionRole.Assistant, "Largo análisis legal ...");            // 4
        return c;
    }

    [Fact]
    public void La_peticion_lleva_ids_y_une_los_mensajes_del_mismo_lado()
    {
        var c = Seeded();
        c.Add(SectionRole.User, "sigamos");                                           // 5 (petición actual)
        c.Apply([new ReplaceCommand([3, 4], [new NewSection("Conclusión: MIT")])]);   // 6 summary, en el sitio de #3
        var msgs = ContextRequestBuilder.Build(c);
        Assert.Equal([ChatRole.User, ChatRole.Assistant, ChatRole.User], msgs.Select(m => m.Role));
        Assert.Equal("[#1 user] Seguimos con el proyecto", msgs[0].Text);
        Assert.Equal("[#2 assistant] Vale\n\n[#6 summary] Conclusión: MIT", msgs[1].Text);   // el resumen, del lado de la IA
        Assert.Equal("[#5 user] sigamos", msgs[2].Text);
    }

    [Fact]
    public async Task Herramienta_context_compacta_y_la_respuesta_se_guarda()
    {
        var c = Seeded();
        var chat = new FakeChat().Say("Volvamos al proyecto.",
            Ctx("""{"context":[{"op":"replace","ids":[3,4],"with":[{"text":"Conclusión: MIT"}]}]}"""));
        var s = new ChatSession(c, chat, "Eres un asistente.");
        var shown = new List<string>();

        var r = await s.SendAsync("Vale, volvamos", shown.Add);

        Assert.Single(chat.Calls);
        Assert.Empty(r.Errors);
        Assert.Equal("Volvamos al proyecto.", string.Concat(shown));
        // La petición enviada ya llevaba las herramientas y el prompt de contexto
        Assert.Equal("context", chat.Calls[0].Request.Tools.Single().Name);
        Assert.Contains("Conversation context", chat.Calls[0].Request.SystemPrompt);
        Assert.StartsWith("Eres un asistente.", chat.Calls[0].Request.SystemPrompt);
        // Resultado: 1,2, resumen, petición actual y respuesta
        Assert.Equal(["Seguimos con el proyecto", "Vale", "Conclusión: MIT", "Vale, volvamos", "Volvamos al proyecto."],
            c.Active.Select(x => x.Text));
        Assert.True(r.Applied.Single().TokensSaved > 0);
    }

    [Fact]
    public async Task Herramienta_sin_texto_provoca_una_continuacion_con_el_resultado()
    {
        var c = Seeded();
        var chat = new FakeChat()
            .Say("", Ctx("""{"context":[{"op":"drop","ids":[4]}]}"""))
            .Say("Aquí está la respuesta.");
        var s = new ChatSession(c, chat, "sys");

        var r = await s.SendAsync("hola", _ => { });

        Assert.Equal(2, chat.Calls.Count);
        var second = chat.Calls[1].History;
        Assert.Equal(ChatRole.Assistant, second[^2].Role);
        Assert.Equal("[\"raw\"]", second[^2].RawContentJson);
        var result = Assert.Single(second[^1].ToolResults!);
        Assert.False(result.IsError);
        Assert.StartsWith("ok:", result.Content);
        Assert.Equal("Aquí está la respuesta.", r.Text);
    }

    [Fact]
    public async Task Orden_invalida_no_cambia_nada_y_se_informa_a_la_IA()
    {
        var c = Seeded();
        var chat = new FakeChat()
            .Say("Respuesta.", Ctx("""{"context":[{"op":"drop","ids":[99]}]}"""))
            .Say("Corregido.");
        var s = new ChatSession(c, chat, "sys");

        var r = await s.SendAsync("hola", _ => { });

        Assert.Equal(2, chat.Calls.Count);
        var tr = Assert.Single(chat.Calls[1].History[^1].ToolResults!);
        Assert.True(tr.IsError);
        Assert.Contains("#99", tr.Content);
        Assert.Single(r.Errors);
        Assert.Equal(SectionState.Active, c.Find(4)!.State);
        Assert.Equal("Respuesta.Corregido.", r.Text);
    }

    [Fact]
    public async Task Herramienta_desconocida_y_argumentos_rotos_se_devuelven_como_error()
    {
        var c = Seeded();
        var chat = new FakeChat()
            .Say("x", ToolCall.Create("a", "otra", "{}"), Ctx("{no es json"))
            .Say("y");
        var s = new ChatSession(c, chat, "sys");
        await s.SendAsync("hola", _ => { });
        var results = chat.Calls[1].History[^1].ToolResults!;
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(r.IsError));
    }

    [Fact]
    public async Task Maximo_de_rondas()
    {
        var c = Seeded();
        var chat = new FakeChat();
        for (int i = 0; i < 5; i++) chat.Say("", Ctx("""{"context":[{"op":"drop","ids":[99]}]}"""));
        var s = new ChatSession(c, chat, "sys", new ChatSessionOptions { MaxRounds = 2 });
        await s.SendAsync("hola", _ => { });
        Assert.Equal(2, chat.Calls.Count);
    }

    [Fact]
    public async Task Sin_ordenes_es_una_sola_peticion_y_se_quita_la_cabecera_imitada()
    {
        var c = Seeded();
        var chat = new FakeChat().Say("[#7 assistant] Hola.");
        var s = new ChatSession(c, chat, "sys");
        var r = await s.SendAsync("hola", _ => { });
        Assert.Single(chat.Calls);
        Assert.Equal("Hola.", r.Text);
        Assert.Equal("Hola.", c.Active.Last().Text);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(1000)]
    public async Task Modo_bloque_oculta_el_bloque_aunque_llegue_en_trozos(int chunk)
    {
        var c = Seeded();
        const string answer = "Volvamos al proyecto.\n<raven-context>{\"context\":[{\"op\":\"replace\",\"ids\":[3,4],\"with\":[{\"text\":\"Conclusión: MIT\"}]}]}</raven-context>";
        var chat = new FakeChat().SayChunked(answer, chunk);
        var s = new ChatSession(c, chat, "sys", new ChatSessionOptions { UseTool = false });
        var shown = new List<string>();

        var r = await s.SendAsync("vale", shown.Add);

        Assert.Empty(chat.Calls[0].Request.Tools);
        Assert.Contains("<raven-context>", chat.Calls[0].Request.SystemPrompt);
        Assert.Equal("Volvamos al proyecto.\n", string.Concat(shown));
        Assert.Empty(r.Errors);
        Assert.Contains("Conclusión: MIT", c.Active.Select(x => x.Text));
        Assert.DoesNotContain("Largo análisis legal ...", c.Active.Select(x => x.Text));
    }

    [Fact]
    public async Task Modo_bloque_con_json_malo_se_informa_y_se_continua()
    {
        var c = Seeded();
        var chat = new FakeChat()
            .Say("Hola <raven-context>{rota</raven-context>")
            .Say("Hola otra vez.");
        var s = new ChatSession(c, chat, "sys", new ChatSessionOptions { UseTool = false });
        var r = await s.SendAsync("hola", _ => { });
        Assert.Equal(2, chat.Calls.Count);
        Assert.StartsWith("[client]", chat.Calls[1].History[^1].Text);
        Assert.Single(r.Errors);
    }

    [Fact]
    public void Filtro_deja_pasar_un_menor_que_que_no_es_etiqueta()
    {
        var f = new ContextBlockFilter();
        var o = new List<string>();
        foreach (var ch in "if a <b and <raven> end") f.Feed(ch.ToString(), o.Add);
        f.Flush(o.Add);
        Assert.Equal("if a <b and <raven> end", string.Concat(o));
        Assert.Empty(f.Blocks);
    }

    [Fact]
    public void Filtro_con_bloque_sin_cerrar_lo_descarta_y_avisa()
    {
        var f = new ContextBlockFilter();
        var o = new List<string>();
        f.Feed("texto <raven-context>{\"context\":[", o.Add);
        f.Flush(o.Add);
        Assert.Equal("texto ", string.Concat(o));
        Assert.True(f.Unclosed);
        Assert.Empty(f.Blocks);
    }
}

public class CompactionPassTests
{
    private static ConversationContext Seeded()
    {
        var c = new ConversationContext();
        c.Add(SectionRole.User, "Seguimos con el proyecto");                  // 1
        c.Add(SectionRole.Assistant, "Vale");                                 // 2
        c.Add(SectionRole.User, "¿Puedo publicarlo con MIT?");                // 3
        c.Add(SectionRole.Assistant, new string('x', 600));                   // 4 largo
        return c;
    }

    private static ChatSessionOptions Pass(bool inline = false, int min = 0) =>
        new() { InlineCommands = inline, CompactionPass = true, CompactionMinTokens = min, CompactionKeepRecent = 0 };

    [Fact]
    public async Task La_pasada_aparte_compacta_despues_de_responder()
    {
        var c = Seeded();
        var chat = new FakeChat()
            .Say("Volvamos al proyecto.")
            .Say("""{"context":[{"op":"replace","ids":[3,4],"with":[{"text":"Conclusión: MIT"}]}]}""");
        var s = new ChatSession(c, chat, "sys", Pass());

        var r = await s.SendAsync("Vale, volvamos", _ => { });

        Assert.Equal(2, chat.Calls.Count);
        // la conversación va limpia: sin herramienta, sin prompt de contexto, sin ids
        Assert.Empty(chat.Calls[0].Request.Tools);
        Assert.Equal("sys", chat.Calls[0].Request.SystemPrompt);
        Assert.DoesNotContain("[#", string.Concat(chat.Calls[0].History.Select(m => m.Text)));
        // la pasada ve las secciones con ids y su propio prompt
        Assert.Equal(ContextCompactor.SystemPrompt, chat.Calls[1].Request.SystemPrompt);
        Assert.Contains("[#3 user]", chat.Calls[1].History[0].Text);
        Assert.True(r.Compaction!.Changed);
        Assert.Contains("Conclusión: MIT", c.Active.Select(x => x.Text));
        Assert.Equal("Volvamos al proyecto.", r.Text);
    }

    [Fact]
    public async Task La_pasada_acepta_prosa_y_vallas_alrededor_del_json()
    {
        var c = Seeded();
        var chat = new FakeChat().Say("ok")
            .Say("Claro, aquí va:\n```json\n{\"context\":[{\"op\":\"drop\",\"ids\":[4]}]}\n```\nEspero que sirva.");
        var r = await new ChatSession(c, chat, "sys", Pass()).SendAsync("hola", _ => { });
        Assert.True(r.Compaction!.Changed);
        Assert.Equal(SectionState.Dropped, c.Find(4)!.State);
    }

    [Fact]
    public async Task Sin_nada_que_compactar_no_cambia_nada()
    {
        var c = Seeded();
        var chat = new FakeChat().Say("ok").Say("""{"context":[]}""");
        var r = await new ChatSession(c, chat, "sys", Pass()).SendAsync("hola", _ => { });
        Assert.False(r.Compaction!.Changed);
        Assert.Null(r.Compaction.Error);
        Assert.Equal(6, c.Active.Count());
    }

    [Fact]
    public async Task Por_debajo_del_umbral_no_hay_segunda_peticion()
    {
        var c = new ConversationContext();
        var chat = new FakeChat().Say("ok");
        var r = await new ChatSession(c, chat, "sys", Pass(min: 1000)).SendAsync("hola", _ => { });
        Assert.Single(chat.Calls);
        Assert.Null(r.Compaction);
    }

    [Fact]
    public async Task Si_las_ordenes_fallan_reintenta_diciendole_el_error()
    {
        var c = Seeded();
        var chat = new FakeChat().Say("ok")
            .Say("""{"context":[{"op":"drop","ids":[99]}]}""")
            .Say("""{"context":[{"op":"drop","ids":[4]}]}""");
        var r = await new ChatSession(c, chat, "sys", Pass()).SendAsync("hola", _ => { });
        Assert.Equal(3, chat.Calls.Count);
        var retry = chat.Calls[2].History;
        Assert.Contains("#99", retry[^1].Text);
        Assert.Equal(2, r.Compaction!.Attempts);
        Assert.True(r.Compaction.Changed);
    }

    [Fact]
    public async Task Si_la_IA_no_da_json_en_dos_intentos_se_informa_y_no_se_cambia_nada()
    {
        var c = Seeded();
        var chat = new FakeChat().Say("ok").Say("no sé").Say("tampoco");
        var r = await new ChatSession(c, chat, "sys", Pass()).SendAsync("hola", _ => { });
        Assert.False(r.Compaction!.Changed);
        Assert.NotNull(r.Compaction.Error);
        Assert.Equal(6, c.Active.Count());
    }

    [Fact]
    public async Task Sin_ordenes_en_linea_los_resumenes_van_como_texto_plano()
    {
        var c = Seeded();
        c.Add(SectionRole.User, "sigamos");
        c.Apply([new ReplaceCommand([3, 4], [new NewSection("Conclusión: MIT")])]);
        var chat = new FakeChat().Say("ok");
        await new ChatSession(c, chat, "sys", new ChatSessionOptions { InlineCommands = false }).SendAsync("hola", _ => { });
        var all = string.Concat(chat.Calls[0].History.Select(m => m.Text));
        Assert.Contains("Summary of an earlier part of the conversation: Conclusión: MIT", all);
        Assert.DoesNotContain("[#", all);
    }

    [Theory]
    [InlineData("""solo texto""", null)]
    [InlineData("""x {"a":1} y""", """{"a":1}""")]
    [InlineData("""{"a":"} no cierra {","b":[{"c":2}]} fin""", """{"a":"} no cierra {","b":[{"c":2}]}""")]
    [InlineData("""{ sin cierre  y luego {"b":1}""", """{"b":1}""")]
    [InlineData("""{"a":"comilla \" dentro"}""", """{"a":"comilla \" dentro"}""")]
    public void Extrae_el_primer_objeto_json(string text, string? expected)
        => Assert.Equal(expected, ContextJson.ExtractObject(text));
}

public class SummarySideTests
{
    [Fact]
    public void Un_resumen_que_abre_la_conversacion_va_del_lado_del_usuario()
    {
        var c = new ConversationContext();
        c.Add(SectionRole.User, "a");
        c.Add(SectionRole.Assistant, "b");
        c.Add(SectionRole.User, "c");
        c.Apply([new ReplaceCommand([1, 2], [new NewSection("Resumen")])]);
        var msgs = ContextRequestBuilder.Build(c);
        Assert.Equal(ChatRole.User, msgs[0].Role);
        Assert.Equal("[#4 summary] Resumen\n\n[#3 user] c", msgs[0].Text);
    }

    [Fact]
    public async Task La_pasada_ignora_las_ordenes_pin()
    {
        var c = new ConversationContext();
        c.Add(SectionRole.User, "a"); c.Add(SectionRole.Assistant, "b"); c.Add(SectionRole.User, "c");
        var chat = new FakeChat().Say("""{"context":[{"op":"pin","ids":[2]}]}""");
        var r = await ContextCompactor.RunAsync(c, chat);
        Assert.False(r.Changed);
        Assert.False(c.Find(2)!.Pinned);
    }
}

public class CompactionRecentTests
{
    [Fact]
    public async Task La_pasada_no_toca_lo_reciente_y_se_lo_dice_a_la_IA()
    {
        var c = new ConversationContext();
        for (int i = 0; i < 3; i++) { c.Add(SectionRole.User, $"u{i}"); c.Add(SectionRole.Assistant, $"a{i}"); } // 1..6
        c.Add(SectionRole.User, "u3");                                                                       // 7
        var chat = new FakeChat()
            .Say("""{"context":[{"op":"replace","ids":[5,6],"with":[{"text":"R"}]}]}""")   // 5,6 son de las 4 últimas
            .Say("""{"context":[{"op":"replace","ids":[1,2],"with":[{"text":"R"}]}]}""");
        var r = await ContextCompactor.RunAsync(c, chat, keepRecent: 4);
        Assert.Equal(2, r.Attempts);
        Assert.Contains("too recent", chat.Calls[1].History[^1].Text);
        Assert.Contains("#5", chat.Calls[1].History[^1].Text);
        Assert.True(r.Changed);
        Assert.Equal(SectionState.Replaced, c.Find(1)!.State);
        Assert.Equal(SectionState.Active, c.Find(5)!.State);
    }
}

public class PhaseTests
{
    [Fact]
    public async Task Avisa_de_las_fases_en_orden()
    {
        var c = new ConversationContext();
        c.Add(SectionRole.User, new string('x', 800));
        var chat = new FakeChat().Say("ok").Say("""{"context":[]}""");
        var s = new ChatSession(c, chat, "sys", new ChatSessionOptions { InlineCommands = false, CompactionPass = true, CompactionMinTokens = 0 });
        var phases = new List<string>();
        s.PhaseChanged += phases.Add;
        await s.SendAsync("hola", _ => { });
        Assert.Equal(["answered", "compacting"], phases);
    }
}

public class FailureTests
{
    private sealed class Boom : IChatClient
    {
        public Task<ChatTurn> ChatAsync(IReadOnlyList<ChatMessage> history, ChatRequest request, Action<string> onText,
            Action<string>? onThinking, CancellationToken ct) => throw new InvalidOperationException("sin red");
    }

    [Fact]
    public async Task Si_la_peticion_falla_el_mensaje_no_se_queda_en_el_contexto()
    {
        var c = new ConversationContext();
        c.Add(SectionRole.User, "a"); c.Add(SectionRole.Assistant, "b");
        var s = new ChatSession(c, new Boom(), "sys");
        await Assert.ThrowsAsync<InvalidOperationException>(() => s.SendAsync("hola", _ => { }));
        Assert.Equal(2, c.All.Count);
        Assert.Equal(4, c.Add(SectionRole.User, "c").Id); // el id 3 no se reutiliza
    }

    [Fact]
    public async Task Si_falla_la_pasada_la_respuesta_se_conserva()
    {
        var c = new ConversationContext();
        var chat = new FakeChat().Say("respuesta").Then((_, _, _) => throw new InvalidOperationException("sin red"));
        var s = new ChatSession(c, chat, "sys", new ChatSessionOptions { InlineCommands = false, CompactionPass = true, CompactionMinTokens = 0 });
        var r = await s.SendAsync("hola", _ => { });
        Assert.Equal("respuesta", r.Text);
        Assert.Equal("sin red", r.Compaction!.Error);
        Assert.Equal(2, c.Active.Count());
    }

    [Fact]
    public void RemoveLast_solo_quita_la_ultima()
    {
        var c = new ConversationContext();
        var a = c.Add(SectionRole.User, "a"); var b = c.Add(SectionRole.User, "b");
        Assert.False(c.RemoveLast(a.Id));
        Assert.True(c.RemoveLast(b.Id));
        Assert.Single(c.All);
    }
}
