using Raven.Context;

namespace Raven.Tests;

public class ContextCommandParserTests
{
    [Fact]
    public void Lee_el_ejemplo_de_la_documentacion()
    {
        const string json = """
        { "context": [
          { "op": "replace", "ids": [31,32,33], "with": [ { "role": "summary", "topic": "duda-legal", "text": "Conclusión" } ] },
          { "op": "rewrite", "id": 12, "text": "Corto" },
          { "op": "drop", "ids": [40] },
          { "op": "pin", "ids": [3] },
          { "op": "unpin", "ids": [4] },
          { "op": "push_topic", "topic": "t" },
          { "op": "pop_topic", "conclusion": "c" }
        ] }
        """;
        Assert.True(ContextCommandParser.TryParse(json, out var cmds, out var err), err);
        Assert.Equal(7, cmds.Count);
        var r = Assert.IsType<ReplaceCommand>(cmds[0]);
        Assert.Equal([31, 32, 33], r.Ids);
        Assert.Equal("duda-legal", r.With[0].Topic);
        Assert.Equal(12, Assert.IsType<RewriteCommand>(cmds[1]).Id);
        Assert.False(Assert.IsType<PinCommand>(cmds[4]).Pinned);
        Assert.Equal("c", Assert.IsType<PopTopicCommand>(cmds[6]).Conclusion);
    }

    [Fact]
    public void Acepta_la_lista_directa_y_el_rol_por_defecto_es_summary()
    {
        Assert.True(ContextCommandParser.TryParse("""[{"op":"replace","ids":[1],"with":[{"text":"x"}]}]""", out var cmds, out _));
        Assert.Equal(SectionRole.Summary, Assert.IsType<ReplaceCommand>(cmds[0]).With[0].Role);
    }

    [Theory]
    [InlineData("no es json")]
    [InlineData("""{ "otra": [] }""")]
    [InlineData("""{ "context": 5 }""")]
    [InlineData("""[{"op":"vuela"}]""")]
    [InlineData("""[{"ids":[1]}]""")]
    [InlineData("""[{"op":"drop","ids":["a"]}]""")]
    [InlineData("""[{"op":"drop"}]""")]
    [InlineData("""[{"op":"replace","ids":[1],"with":[{"text":"x","role":"robot"}]}]""")]
    [InlineData("""[{"op":"replace","ids":[1],"with":[{"role":"summary"}]}]""")]
    [InlineData("""[{"op":"rewrite","id":1}]""")]
    [InlineData("""[5]""")]
    public void Json_invalido_da_error_y_ninguna_orden(string json)
    {
        Assert.False(ContextCommandParser.TryParse(json, out var cmds, out var err));
        Assert.Empty(cmds);
        Assert.False(string.IsNullOrEmpty(err));
    }

    [Fact]
    public void De_json_a_contexto()
    {
        var c = new ConversationContext();
        for (int i = 0; i < 3; i++) c.Add(SectionRole.User, $"u{i}");
        ContextCommandParser.TryParse("""{"context":[{"op":"replace","ids":[1,2],"with":[{"text":"R"}]}]}""", out var cmds, out _);
        Assert.True(c.Apply(cmds).Ok);
        Assert.Equal(["R", "u2"], c.Active.Select(s => s.Text));
    }
}

public class ContextCommandParserLenientTests
{
    [Fact]
    public void Acepta_una_orden_suelta_sin_envoltura()
    {
        Assert.True(ContextCommandParser.TryParse("""{"op":"drop","ids":[3]}""", out var cmds, out var err), err);
        Assert.Equal([3], Assert.IsType<DropCommand>(Assert.Single(cmds)).Ids);
    }

    [Fact]
    public void Acepta_with_como_lista_de_textos()
    {
        Assert.True(ContextCommandParser.TryParse("""{"op":"replace","ids":[3,4],"with":["Resumen"]}""", out var cmds, out var err), err);
        var r = Assert.IsType<ReplaceCommand>(Assert.Single(cmds));
        Assert.Equal("Resumen", r.With[0].Text);
        Assert.Equal(SectionRole.Summary, r.With[0].Role);
    }

    [Fact]
    public void Una_orden_suelta_invalida_sigue_siendo_error()
    {
        Assert.False(ContextCommandParser.TryParse("""{"op":"vuela"}""", out var cmds, out var err));
        Assert.Empty(cmds);
        Assert.StartsWith("orden 1:", err);
    }
}
