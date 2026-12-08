using Raven.Ai;
using Raven.Behavior;

namespace Raven.Tests;

public class BehaviorTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    // ---------------- temporizador de pensamientos ----------------

    [Fact]
    public void Planificador_desactivado_nunca_pide_pensar()
    {
        var s = new ThoughtScheduler(() => 0.5);
        Assert.False(s.ShouldStart(T0));
        Assert.False(s.ShouldStart(T0.AddHours(5)));
    }

    [Fact]
    public void La_primera_consulta_solo_programa_y_respeta_el_minimo()
    {
        var s = new ThoughtScheduler(() => 0.0) { Enabled = true, Min = TimeSpan.FromSeconds(2), Max = TimeSpan.FromSeconds(3) };
        Assert.False(s.ShouldStart(T0));                       // programa
        Assert.Equal(T0.AddSeconds(2), s.Due);                 // azar 0 → exactamente el mínimo
        Assert.False(s.ShouldStart(T0.AddSeconds(1.9)));
        Assert.True(s.ShouldStart(T0.AddSeconds(2)));
    }

    [Fact]
    public void El_azar_se_reparte_entre_minimo_y_maximo()
    {
        var s = new ThoughtScheduler(() => 1.0) { Enabled = true, Min = TimeSpan.FromSeconds(2), Max = TimeSpan.FromSeconds(3) };
        s.ShouldStart(T0);
        Assert.Equal(T0.AddSeconds(3), s.Due);
        var half = new ThoughtScheduler(() => 0.5) { Enabled = true, Min = TimeSpan.FromSeconds(2), Max = TimeSpan.FromSeconds(3) };
        half.ShouldStart(T0);
        Assert.Equal(T0.AddSeconds(2.5), half.Due);
    }

    [Fact]
    public void La_espera_cuenta_desde_que_termina_el_pensamiento()
    {
        var s = new ThoughtScheduler(() => 0.0) { Enabled = true, Min = TimeSpan.FromSeconds(2), Max = TimeSpan.FromSeconds(3) };
        s.ShouldStart(T0);
        Assert.True(s.ShouldStart(T0.AddSeconds(2)));
        s.Begin();
        Assert.False(s.ShouldStart(T0.AddSeconds(10)));        // pensando: no se empieza otro
        s.End(T0.AddSeconds(30));                              // tardó 28 s en pensar
        Assert.Equal(T0.AddSeconds(32), s.Due);                // los 2 s cuentan desde el final
        Assert.False(s.ShouldStart(T0.AddSeconds(31.9)));
        Assert.True(s.ShouldStart(T0.AddSeconds(32)));
    }

    [Fact]
    public void Reactivar_reprograma_desde_cero()
    {
        var s = new ThoughtScheduler(() => 0.0) { Enabled = true, Min = TimeSpan.FromSeconds(5), Max = TimeSpan.FromSeconds(5) };
        s.ShouldStart(T0);
        s.Enabled = false;
        Assert.False(s.ShouldStart(T0.AddHours(1)));
        s.Enabled = true;
        Assert.False(s.ShouldStart(T0.AddHours(2)));           // programa de nuevo, sin disparar
        Assert.Equal(T0.AddHours(2).AddSeconds(5), s.Due);
    }

    [Fact]
    public void Maximo_menor_que_el_minimo_se_trata_como_igual()
    {
        var s = new ThoughtScheduler(() => 0.9) { Enabled = true, Min = TimeSpan.FromSeconds(4), Max = TimeSpan.FromSeconds(1) };
        s.ShouldStart(T0);
        Assert.Equal(T0.AddSeconds(4), s.Due);
    }

    // ---------------- ánimo y personalidad ----------------

    [Fact]
    public void Una_seria_tarda_mas_en_aburrirse_que_una_juguetona()
    {
        var serious = new Mood(); var playful = new Mood();
        for (int i = 0; i < 120; i++) { serious.Tick(1, Personality.Serious_); playful.Tick(1, Personality.Playful_); }
        Assert.True(playful.Boredom > serious.Boredom);
    }

    [Fact]
    public void Con_mucho_aburrimiento_y_poca_paciencia_se_pica()
    {
        var mood = new Mood();
        for (int i = 0; i < 1500; i++) mood.Tick(1, Personality.Grumpy);
        Assert.True(mood.Irritation > 0.3, $"irritación {mood.Irritation}");
        Assert.Contains(mood.Current(Personality.Grumpy), new[] { Emotion.Annoyed, Emotion.Angry });
        var kind = new Mood();
        for (int i = 0; i < 1500; i++) kind.Tick(1, Personality.Kind);
        Assert.True(kind.Irritation < mood.Irritation);
    }

    [Fact]
    public void Hablarle_quita_el_aburrimiento_y_calma()
    {
        var mood = new Mood { Boredom = 0.9, Irritation = 0.8 };
        mood.UserSpoke(Personality.Balanced);
        Assert.Equal(0, mood.Boredom);
        Assert.Equal(0.4, mood.Irritation, 3);
        Assert.Equal(0, mood.IdleSeconds);
    }

    [Fact]
    public void Los_ajustes_se_acotan_y_el_prompt_los_nombra()
    {
        var p = new Personality("  ", 5, -1, double.NaN, 0.5, 0.5, 0.5, " bromista ").Clamp();
        Assert.Equal("Personalizada", p.Name);
        Assert.Equal(1, p.Playful); Assert.Equal(0, p.Serious); Assert.Equal(0.5, p.Temper);
        Assert.Contains("bromista", p.ToPrompt());
        Assert.Contains("playfulness 1.0", p.ToPrompt());
    }

    [Fact]
    public void Las_emociones_se_reconocen_en_dos_idiomas()
    {
        Assert.Equal(Emotion.Angry, Emotions.Parse("Enfadada"));
        Assert.Equal(Emotion.Bored, Emotions.Parse(" bored "));
        Assert.Null(Emotions.Parse("fabulosa"));
        Assert.Contains("annoyed", Emotions.AllNames);
    }

    // ---------------- pensamiento (IA) ----------------

    private static ThoughtInput Input() => new(Personality.Playful_, new Mood(), "chatting about a notes app",
        "[#1 user] hola", [], "", ["wave"], T0);

    [Fact]
    public void Se_lee_un_pensamiento_aunque_venga_con_prosa_y_valla()
    {
        const string answer = "Claro:\n```json\n{\"thought\":\"Me aburro un poco.\",\"emotion\":\"aburrida\",\"say\":\"¿Seguimos?\",\"urge\":\"0.7\",\"remember\":\"true\",\"animation\":\"wave\"}\n```";
        Assert.True(ThoughtEngine.TryParse(answer, T0, out var t));
        Assert.Equal("Me aburro un poco.", t.Text);
        Assert.Equal(Emotion.Bored, t.Emotion);
        Assert.Equal("¿Seguimos?", t.Say);
        Assert.Equal(0.7, t.Urge, 3);
        Assert.True(t.Remember);
        Assert.Equal("wave", t.Animation);
    }

    [Fact]
    public void Say_null_y_urge_fuera_de_rango()
    {
        Assert.True(ThoughtEngine.TryParse("{\"thought\":\"hm\",\"emotion\":\"neutral\",\"say\":null,\"urge\":5,\"animation\":\"null\"}", T0, out var t));
        Assert.Null(t.Say); Assert.Null(t.Animation); Assert.Equal(1, t.Urge); Assert.False(t.Remember);
    }

    [Fact]
    public void Sin_texto_de_pensamiento_no_vale()
    {
        Assert.False(ThoughtEngine.TryParse("{\"emotion\":\"happy\"}", T0, out _));
        Assert.False(ThoughtEngine.TryParse("no hay json", T0, out _));
    }

    [Fact]
    public async Task Un_pensamiento_reintenta_una_vez_si_la_respuesta_no_sirve()
    {
        var chat = new FakeChat().Say("pues no sé").Say("{\"thought\":\"ahora sí\",\"emotion\":\"happy\"}");
        var t = await ThoughtEngine.RunAsync(chat, Input());
        Assert.Equal("ahora sí", t!.Text);
        Assert.Equal(2, chat.Calls.Count);
        Assert.Contains("ONLY the JSON", chat.Calls[1].History[^1].Text);
    }

    [Fact]
    public async Task Sin_respuesta_valida_devuelve_null()
    {
        var chat = new FakeChat().Say("a").Say("b");
        Assert.Null(await ThoughtEngine.RunAsync(chat, Input()));
    }

    [Fact]
    public void El_prompt_lleva_personalidad_animo_conversacion_y_pensamientos_previos()
    {
        var input = Input() with { Recent = [new Thought(T0, "pensé algo antes", Emotion.Neutral, null, null, false, 0)], Environment = "3 windows open" };
        var prompt = ThoughtEngine.BuildPrompt(input);
        Assert.Contains("Juguetona", prompt);
        Assert.Contains("Mood now", prompt);
        Assert.Contains("[#1 user] hola", prompt);
        Assert.Contains("- pensé algo antes", prompt);
        Assert.Contains("3 windows open", prompt);
        Assert.Contains("wave", prompt);
    }

    [Fact]
    public void El_registro_de_pensamientos_tiene_limite()
    {
        var log = new ThoughtLog(3);
        for (int i = 0; i < 5; i++) log.Add(new Thought(T0, $"p{i}", Emotion.Neutral, null, null, false, 0));
        Assert.Equal(["p2", "p3", "p4"], log.Recent(10).Select(t => t.Text));
        Assert.Equal(["p4"], log.Recent(1).Select(t => t.Text));
    }
}
