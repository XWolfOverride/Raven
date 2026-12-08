namespace Raven.Context;

/// <summary>Cómo ve el modelo cada sección: con su id, para poder referenciarla en las órdenes.</summary>
public static class ContextRenderer
{
    public static string Role(SectionRole role) => role switch
    {
        SectionRole.User => "user",
        SectionRole.Assistant => "assistant",
        _ => "summary",
    };

    /// <summary>Formato <c>[#14 user] texto</c>; con hilo, <c>[#14 user topic:duda-legal] texto</c>; fijada: <c>pinned</c>.</summary>
    public static string Format(Section s)
    {
        var head = $"#{s.Id} {Role(s.Role)}";
        if (s.Topic is not null) head += $" topic:{s.Topic}";
        if (s.Pinned) head += " pinned";
        return $"[{head}] {s.Text}";
    }
}
