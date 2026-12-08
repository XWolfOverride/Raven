namespace Raven.Context;

/// <summary>Sección nueva que acompaña a una orden <see cref="ReplaceCommand"/>.</summary>
public sealed record NewSection(string Text, SectionRole Role = SectionRole.Summary, string? Topic = null);

/// <summary>Orden de contexto de la IA. Se aplican en bloque con <see cref="ConversationContext.Apply"/>.</summary>
public abstract record ContextCommand;

/// <summary>Sustituye 1..n secciones (contiguas o no) por 1..n nuevas, colocadas donde estaba la primera sustituida.</summary>
public sealed record ReplaceCommand(IReadOnlyList<int> Ids, IReadOnlyList<NewSection> With) : ContextCommand;

/// <summary>Reescribe el texto de una sección conservando su id.</summary>
public sealed record RewriteCommand(int Id, string Text) : ContextCommand;

/// <summary>Retira secciones sin sustituirlas.</summary>
public sealed record DropCommand(IReadOnlyList<int> Ids) : ContextCommand;

/// <summary>Fija (<c>Pinned = true</c>) o suelta secciones: las fijadas nunca las toca la IA.</summary>
public sealed record PinCommand(IReadOnlyList<int> Ids, bool Pinned = true) : ContextCommand;

/// <summary>Empieza un hilo etiquetado (una digresión): las secciones que se añadan llevarán la etiqueta.</summary>
public sealed record PushTopicCommand(string Topic) : ContextCommand;

/// <summary>Cierra el hilo actual: sus secciones activas se sustituyen por una sola con la conclusión.</summary>
public sealed record PopTopicCommand(string Conclusion) : ContextCommand;

/// <summary>Resultado de aplicar un bloque de órdenes. Si <see cref="Ok"/> es falso no se ha aplicado ninguna.</summary>
public sealed record ApplyResult(bool Ok, IReadOnlyList<string> Errors, int TokensBefore, int TokensAfter)
{
    public int TokensSaved => TokensBefore - TokensAfter;
}
