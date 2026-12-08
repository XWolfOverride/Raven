using Raven.Behavior;
using Raven.Behavior.Script;

namespace Raven.Tests;

public class ScriptTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private sealed class FakeHost : IScriptHost
    {
        public List<string> Log = [];
        public Action<string?>? Answer;
        public void Say(string text) => Log.Add("say:" + text);
        public void SetEmotion(Emotion e) => Log.Add("emo:" + e);
        public void Play(string a) => Log.Add("play:" + a);
        public void AskAi(string p) => Log.Add("ai:" + p);
        public void Remember(string t) => Log.Add("rem:" + t);
        public void DelayThoughts(TimeSpan t) => Log.Add("delay:" + t.TotalSeconds);
        public void Ask(string q, IReadOnlyList<string> o, bool c, Action<string?> a) { Log.Add($"ask:{q}|{string.Join(",", o)}|{c}"); Answer = a; }
    }

    [Fact]
    public void Lee_reglas_y_soliloquio()
    {
        var s = ScriptParser.Parse("""
            now:
              say "Hola"
              wait 5s
              say "¿Qué haces?"
            on cursor_near 120 cooldown 30s:
              emotion surprised
              play wave
            every 45s:
              ask_ai "propón un tema"
            """);
        Assert.Empty(s.Errors);
        Assert.Equal(3, s.Now.Count);
        Assert.Equal(2, s.Rules.Count);
        Assert.Equal(ScriptEvent.CursorNear, s.Rules[0].Event);
        Assert.Equal(120, s.Rules[0].Arg);
        Assert.Equal(TimeSpan.FromSeconds(30), s.Rules[0].Cooldown);
        Assert.Equal(45, s.Rules[1].Arg);
    }

    [Fact]
    public void Es_tolerante_con_cercas_comillas_y_mayusculas()
    {
        var s = ScriptParser.Parse("```\nNOW\n  SAY “Hola mundo”\n  Wait 2\n  say 'adiós'\n```");
        Assert.Empty(s.Errors);
        Assert.Equal([new SayStep("Hola mundo"), new WaitStep(TimeSpan.FromSeconds(2)), new SayStep("adiós")], s.Now);
    }

    [Fact]
    public void Una_linea_mala_se_anota_y_el_resto_vale()
    {
        var s = ScriptParser.Parse("now:\n  say \"a\"\n  bailar mucho\n  say \"b\"\non volar:\n  say \"x\"\n");
        Assert.Equal(2, s.Now.Count);
        Assert.Equal(3, s.Errors.Count);              // acción desconocida, evento desconocido y su acción suelta
        Assert.Empty(s.Rules);
    }

    [Fact]
    public void Aplica_topes_de_cooldown_espera_y_cadencia()
    {
        var s = ScriptParser.Parse("on clicked cooldown 1s:\n  wait 10m\n  delay_thoughts 5h\nevery 2s:\n  say \"x\"");
        Assert.Equal(TimeSpan.FromSeconds(5), s.Rules[0].Cooldown);
        Assert.Equal(TimeSpan.FromSeconds(60), ((WaitStep)s.Rules[0].Steps[0]).Time);
        Assert.Equal(TimeSpan.FromMinutes(10), ((DelayThoughtsStep)s.Rules[0].Steps[1]).Time);
        Assert.Equal(10, s.Rules[1].Arg);
    }

    [Fact]
    public void Limita_reglas_pasos_y_texto()
    {
        var text = string.Concat(Enumerable.Range(0, 30).Select(i => $"on clicked:\n  say \"{new string('x', 400)}\"\n"));
        var s = ScriptParser.Parse(text);
        Assert.Equal(20, s.Rules.Count);
        Assert.All(s.Rules, r => Assert.True(((SayStep)r.Steps[0]).Text.Length <= 160));
        var many = ScriptParser.Parse("now:\n" + string.Concat(Enumerable.Repeat("  emotion happy\n", 30)));
        Assert.Equal(12, many.Now.Count);
    }

    [Fact]
    public void El_soliloquio_sale_espaciado_sin_pedir_nada_a_la_ia()
    {
        var host = new FakeHost();
        var r = new ScriptRunner(host);
        r.Load(ScriptParser.Parse("now:\n  say \"uno\"\n  wait 10s\n  say \"dos\"\n  wait 10s\n  say \"tres\""), T0);
        r.Tick(T0);
        Assert.Equal(["say:uno"], host.Log);
        r.Tick(T0.AddSeconds(9));
        Assert.Single(host.Log);
        r.Tick(T0.AddSeconds(10));
        r.Tick(T0.AddSeconds(20));
        Assert.Equal(["say:uno", "say:dos", "say:tres"], host.Log);
        Assert.Equal(0, r.Running);
    }

    [Fact]
    public void Dos_frases_seguidas_se_separan()
    {
        var host = new FakeHost();
        var r = new ScriptRunner(host);
        r.Load(ScriptParser.Parse("now:\n  say \"a\"\n  say \"b\""), T0);
        r.Tick(T0);
        Assert.Single(host.Log);
        r.Tick(T0.AddSeconds(2));
        Assert.Single(host.Log);
        r.Tick(T0.AddSeconds(3));
        Assert.Equal(2, host.Log.Count);
    }

    [Fact]
    public void Cursor_cerca_dispara_una_vez_y_respeta_el_enfriamiento()
    {
        var host = new FakeHost();
        var r = new ScriptRunner(host);
        r.Load(ScriptParser.Parse("on cursor_near 100 cooldown 30s:\n  emotion surprised"), T0);
        r.Tick(T0, 500);
        Assert.Empty(host.Log);
        r.Tick(T0.AddSeconds(1), 50);
        Assert.Single(host.Log);
        r.Tick(T0.AddSeconds(2), 50);                      // sigue cerca: no repite
        r.Tick(T0.AddSeconds(3), 400);                     // se aleja (rearma)
        r.Tick(T0.AddSeconds(4), 50);                      // vuelve, pero el enfriamiento no ha pasado
        Assert.Single(host.Log);
        r.Tick(T0.AddSeconds(5), 400);
        r.Tick(T0.AddSeconds(40), 50);
        Assert.Equal(2, host.Log.Count);
    }

    [Fact]
    public void Idle_y_every_funcionan_por_tiempo()
    {
        var host = new FakeHost();
        var r = new ScriptRunner(host);
        r.Load(ScriptParser.Parse("on idle 60s:\n  emotion bored\nevery 20s:\n  play look"), T0);
        r.Tick(T0, idleSeconds: 10);
        r.Tick(T0.AddSeconds(19), idleSeconds: 29);
        Assert.Empty(host.Log);
        r.Tick(T0.AddSeconds(20), idleSeconds: 30);
        Assert.Equal(["play:look"], host.Log);
        r.Tick(T0.AddSeconds(61), idleSeconds: 70);
        Assert.Contains("emo:Bored", host.Log);
        r.Tick(T0.AddSeconds(62), idleSeconds: 80);        // el mismo periodo de inactividad no repite
        Assert.Single(host.Log, x => x == "emo:Bored");
    }

    [Fact]
    public void Ask_espera_la_respuesta_y_la_pasa_como_answer()
    {
        var host = new FakeHost();
        var r = new ScriptRunner(host);
        r.Load(ScriptParser.Parse("now:\n  ask \"¿Guardo?\" \"Sí\" \"No\" custom\n  say \"Dijiste {answer}\""), T0);
        r.Tick(T0);
        Assert.Equal(["ask:¿Guardo?|Sí,No|True"], host.Log);
        r.Tick(T0.AddSeconds(30));
        Assert.Single(host.Log);                           // sigue esperando
        host.Answer!("Sí");
        r.Tick(T0.AddSeconds(31));
        Assert.Equal("say:Dijiste Sí", host.Log[^1]);
    }

    [Fact]
    public void Ask_sin_respuesta_caduca()
    {
        var host = new FakeHost();
        var r = new ScriptRunner(host);
        r.Load(ScriptParser.Parse("now:\n  ask \"¿?\" \"a\"\n  say \"fin\""), T0);
        r.Tick(T0);
        r.Tick(T0.AddMinutes(4));
        Assert.Equal("say:fin", host.Log[^1]);
    }

    [Fact]
    public void Cargar_otro_guion_corta_el_anterior()
    {
        var host = new FakeHost();
        var r = new ScriptRunner(host);
        r.Load(ScriptParser.Parse("now:\n  wait 5s\n  say \"viejo\""), T0);
        r.Tick(T0);
        r.Load(BehaviorScript.Empty, T0.AddSeconds(1));
        r.Tick(T0.AddSeconds(10));
        Assert.Empty(host.Log);
    }

    [Fact]
    public void El_pensamiento_puede_traer_un_guion_como_texto_o_lista()
    {
        Assert.True(Raven.Ai.ThoughtEngine.TryParse("{\"thought\":\"a\",\"emotion\":\"bored\",\"script\":\"now:\\n  say \\\"x\\\"\"}", T0, out var t));
        Assert.Single(ScriptParser.Parse(t.Script).Now);
        Assert.True(Raven.Ai.ThoughtEngine.TryParse("{\"thought\":\"a\",\"script\":[\"now:\",\"  say \\\"x\\\"\"]}", T0, out var l));
        Assert.Single(ScriptParser.Parse(l.Script).Now);
        Assert.True(Raven.Ai.ThoughtEngine.TryParse("{\"thought\":\"a\",\"script\":null}", T0, out var n));
        Assert.Null(n.Script);
    }

    // ---------------- retrasar pensamientos: solo suma ----------------

    [Fact]
    public void Retrasar_alarga_pero_nunca_acorta()
    {
        var s = new ThoughtScheduler(() => 0) { Enabled = true, Min = TimeSpan.FromSeconds(10), Max = TimeSpan.FromSeconds(10) };
        s.ShouldStart(T0);
        Assert.Equal(T0.AddSeconds(10), s.Due);
        s.Postpone(TimeSpan.FromSeconds(10), T0);
        Assert.Equal(T0.AddSeconds(20), s.Due);
        s.Postpone(TimeSpan.FromSeconds(-30), T0);
        s.Postpone(TimeSpan.Zero, T0);
        Assert.Equal(T0.AddSeconds(20), s.Due);
    }

    [Fact]
    public void Retrasar_tiene_tope_y_durante_un_pensamiento_se_aplica_al_siguiente()
    {
        var s = new ThoughtScheduler(() => 0) { Enabled = true, Min = TimeSpan.FromSeconds(10), Max = TimeSpan.FromSeconds(10), MaxPostpone = TimeSpan.FromMinutes(1) };
        s.ShouldStart(T0);
        s.Postpone(TimeSpan.FromHours(1), T0);
        Assert.Equal(T0.AddMinutes(1), s.Due);
        s.Begin();
        s.Postpone(TimeSpan.FromSeconds(15), T0.AddSeconds(5));
        s.End(T0.AddSeconds(20));
        Assert.Equal(T0.AddSeconds(45), s.Due);            // 20 + 10 mínimo + 15 pedidos
    }
}
