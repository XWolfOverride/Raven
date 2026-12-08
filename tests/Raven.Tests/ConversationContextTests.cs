using Raven.Context;

namespace Raven.Tests;

public class ConversationContextTests
{
    // Conversación base: #1 user, #2 assistant, #3 user (duda), #4 assistant, #5 user (otra duda), #6 assistant, #7 user (petición actual)
    private static ConversationContext Sample()
    {
        var c = new ConversationContext();
        c.Add(SectionRole.User, "Quiero hacer el proyecto X");
        c.Add(SectionRole.Assistant, "Vale, empecemos por el diseño");
        c.Add(SectionRole.User, "¿Puedo publicarlo con licencia MIT?");
        c.Add(SectionRole.Assistant, "Largo análisis legal ...");
        c.Add(SectionRole.User, "¿Y si uso una biblioteca GPL?");
        c.Add(SectionRole.Assistant, "Otro análisis largo ...");
        c.Add(SectionRole.User, "Volvamos al proyecto: ¿qué sigue?");
        return c;
    }

    [Fact]
    public void Ids_son_crecientes_y_estables()
    {
        var c = Sample();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], c.All.Select(s => s.Id));
        c.Apply([new ReplaceCommand([3, 4, 5, 6], [new NewSection("Conclusión legal")])]);
        Assert.Equal(9, c.Add(SectionRole.Assistant, "x").Id); // #8 fue el resumen
        Assert.Equal(3, c.Find(3)!.Id);
    }

    [Fact]
    public void Replace_sustituye_varias_por_una_en_el_sitio_de_la_primera()
    {
        var c = Sample();
        var r = c.Apply([new ReplaceCommand([3, 4, 5, 6], [new NewSection("Conclusión: MIT es viable; evitar GPL")])]);
        Assert.True(r.Ok);
        var active = c.Active.ToList();
        Assert.Equal([1, 2, 8, 7], active.Select(s => s.Id));
        Assert.Equal(SectionRole.Summary, active[2].Role);
        Assert.Equal(SectionState.Replaced, c.Find(4)!.State);
        Assert.Equal(8, c.Find(4)!.ReplacedBy);
        Assert.True(r.TokensSaved > 0);
    }

    [Fact]
    public void Replace_por_varias_secciones()
    {
        var c = Sample();
        c.Apply([new ReplaceCommand([3, 4], [new NewSection("A"), new NewSection("B")])]);
        Assert.Equal([1, 2, 8, 9, 5, 6, 7], c.Active.Select(s => s.Id));
    }

    [Fact]
    public void Replace_con_ids_no_contiguos_coloca_el_resumen_donde_estaba_la_primera()
    {
        var c = Sample();
        c.Apply([new ReplaceCommand([3, 6], [new NewSection("R")])]);
        Assert.Equal([1, 2, 8, 4, 5, 7], c.Active.Select(s => s.Id));
    }

    [Fact]
    public void Rewrite_conserva_el_id()
    {
        var c = Sample();
        Assert.True(c.Apply([new RewriteCommand(4, "Resumen corto")]).Ok);
        Assert.Equal("Resumen corto", c.Find(4)!.Text);
        Assert.Equal(7, c.Active.Count());
    }

    [Fact]
    public void Drop_retira_sin_sustituir()
    {
        var c = Sample();
        Assert.True(c.Apply([new DropCommand([5, 6])]).Ok);
        Assert.Equal([1, 2, 3, 4, 7], c.Active.Select(s => s.Id));
        Assert.Equal(SectionState.Dropped, c.Find(5)!.State);
    }

    [Fact]
    public void La_peticion_actual_del_usuario_esta_protegida()
    {
        var c = Sample();
        var r = c.Apply([new DropCommand([7])]);
        Assert.False(r.Ok);
        Assert.Contains("petición actual", r.Errors[0]);
        Assert.Equal(7, c.Active.Count());
    }

    [Fact]
    public void Las_secciones_fijadas_no_se_tocan_y_se_pueden_soltar()
    {
        var c = Sample();
        Assert.True(c.Apply([new PinCommand([3])]).Ok);
        var r = c.Apply([new DropCommand([3])]);
        Assert.False(r.Ok);
        Assert.Contains("fijada", r.Errors[0]);
        Assert.True(c.Apply([new PinCommand([3], false), new DropCommand([3])]).Ok);
    }

    [Fact]
    public void Un_bloque_con_una_orden_invalida_no_aplica_ninguna()
    {
        var c = Sample();
        var r = c.Apply([new DropCommand([3]), new DropCommand([99])]);
        Assert.False(r.Ok);
        Assert.Equal(7, c.Active.Count());
        Assert.Equal(SectionState.Active, c.Find(3)!.State);
        Assert.Contains("#99", r.Errors[0]);
    }

    [Fact]
    public void Las_ordenes_de_un_bloque_se_aplican_en_orden()
    {
        var c = Sample();
        // la segunda orden usa una sección que la primera ya retiró: error y nada aplicado
        var r = c.Apply([new DropCommand([3]), new RewriteCommand(3, "x")]);
        Assert.False(r.Ok);
        Assert.Equal(SectionState.Active, c.Find(3)!.State);
    }

    [Theory]
    [InlineData(new int[] { })]
    [InlineData(new[] { 3, 3 })]
    public void Ids_vacios_o_repetidos_son_error(int[] ids)
    {
        var c = Sample();
        Assert.False(c.Apply([new DropCommand(ids)]).Ok);
    }

    [Fact]
    public void Replace_exige_seccion_nueva_con_texto()
    {
        var c = Sample();
        Assert.False(c.Apply([new ReplaceCommand([3], [])]).Ok);
        Assert.False(c.Apply([new ReplaceCommand([3], [new NewSection("  ")])]).Ok);
    }

    [Fact]
    public void Undo_deshace_el_ultimo_bloque()
    {
        var c = Sample();
        c.Apply([new ReplaceCommand([3, 4, 5, 6], [new NewSection("C")])]);
        Assert.True(c.CanUndo);
        Assert.True(c.Undo());
        Assert.Equal(7, c.Active.Count());
        Assert.Equal(7, c.All.Count);
        Assert.False(c.Undo());
    }

    [Fact]
    public void Un_bloque_fallido_no_deja_nada_que_deshacer()
    {
        var c = Sample();
        c.Apply([new DropCommand([99])]);
        Assert.False(c.CanUndo);
    }

    [Fact]
    public void Restore_recupera_el_grupo_y_retira_el_resumen()
    {
        var c = Sample();
        c.Apply([new ReplaceCommand([3, 4, 5, 6], [new NewSection("C")])]);
        Assert.True(c.Restore(4));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], c.Active.Select(s => s.Id));
        Assert.Equal(SectionState.Dropped, c.Find(8)!.State);
        Assert.True(c.Undo()); // la restauración también se deshace
        Assert.Equal([1, 2, 8, 7], c.Active.Select(s => s.Id));
    }

    [Fact]
    public void Restore_de_una_retirada()
    {
        var c = Sample();
        c.Apply([new DropCommand([5])]);
        Assert.True(c.Restore(5));
        Assert.Equal(7, c.Active.Count());
        Assert.False(c.Restore(5)); // ya activa
        Assert.False(c.Restore(99));
    }

    [Fact]
    public void Restore_de_un_grupo_cubierto_por_un_resumen_ya_sustituido_exige_restaurar_antes_el_externo()
    {
        var c = Sample();
        c.Apply([new ReplaceCommand([3, 4], [new NewSection("R1")])]);   // #8
        c.Apply([new ReplaceCommand([8, 5, 6], [new NewSection("R2")])]); // #9
        Assert.False(c.Restore(3));
        Assert.True(c.Restore(8));
        Assert.True(c.Restore(3));
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], c.Active.Select(s => s.Id));
    }

    [Fact]
    public void Hilo_push_y_pop_colapsan_la_digresion_en_su_conclusion()
    {
        var c = new ConversationContext();
        c.Add(SectionRole.User, "Seguimos con el proyecto");
        c.Add(SectionRole.Assistant, "Vale");
        c.Apply([new PushTopicCommand("duda-legal")]);
        Assert.Equal("duda-legal", c.CurrentTopic);
        c.Add(SectionRole.User, "¿Licencia?");
        c.Add(SectionRole.Assistant, "análisis largo");
        c.Add(SectionRole.User, "gracias, volvamos");
        c.Add(SectionRole.Assistant, "ok");
        var r = c.Apply([new PopTopicCommand("Conclusión: MIT")]);
        Assert.True(r.Ok);
        Assert.Null(c.CurrentTopic);
        // la última sección de usuario (#5) es la petición actual y se queda; lo demás del hilo se colapsa
        var texts = c.Active.Select(s => s.Text).ToList();
        Assert.Contains("Conclusión: MIT", texts);
        Assert.DoesNotContain("análisis largo", texts);
        Assert.Contains("gracias, volvamos", texts);
    }

    [Fact]
    public void Pop_sin_hilo_abierto_es_error()
    {
        var c = Sample();
        Assert.False(c.Apply([new PopTopicCommand("x")]).Ok);
    }

    [Fact]
    public void Las_secciones_nuevas_heredan_el_hilo_actual()
    {
        var c = new ConversationContext();
        c.Apply([new PushTopicCommand("t")]);
        Assert.Equal("t", c.Add(SectionRole.User, "a").Topic);
        Assert.Equal("otro", c.Add(SectionRole.User, "b", "otro").Topic);
    }

    [Fact]
    public void Formato_para_el_modelo_lleva_el_id()
    {
        var c = new ConversationContext();
        var s = c.Add(SectionRole.User, "hola");
        Assert.Equal("[#1 user] hola", ContextRenderer.Format(s));
        Assert.Equal("[#2 assistant topic:t pinned] x", ContextRenderer.Format(new Section(2, SectionRole.Assistant, "x", "t", Pinned: true)));
    }
}
