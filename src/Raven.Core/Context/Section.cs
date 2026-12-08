namespace Raven.Context;

/// <summary>Quién ha escrito la sección. <see cref="Summary"/> la crea una orden de contexto (la IA), no el usuario.</summary>
public enum SectionRole { User, Assistant, Summary }

/// <summary>
/// <see cref="Active"/> se envía al modelo; <see cref="Replaced"/> y <see cref="Dropped"/> no se envían pero se conservan
/// (la interfaz las muestra plegadas y se pueden restaurar).
/// </summary>
public enum SectionState { Active, Replaced, Dropped }

/// <summary>Una sección del contexto. Inmutable: los cambios producen una copia (<c>with</c>).</summary>
public sealed record Section(
    int Id,
    SectionRole Role,
    string Text,
    string? Topic = null,
    SectionState State = SectionState.Active,
    bool Pinned = false,
    int? ReplacedBy = null,
    IReadOnlyList<int>? Replaces = null)
{
    public bool IsActive => State == SectionState.Active;
}
