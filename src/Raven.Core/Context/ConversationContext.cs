namespace Raven.Context;

/// <summary>Opciones de protección frente a las órdenes de la IA.</summary>
public sealed record ContextOptions
{
    /// <summary>La última sección de usuario (la petición actual) no se puede tocar.</summary>
    public bool ProtectLastUserSection { get; init; } = true;
}

/// <summary>
/// Contexto de una conversación como lista de secciones con id estable (creciente, nunca reutilizado ni renumerado).
/// Las órdenes se aplican en bloque y de forma atómica (o se aplican todas o ninguna) y se pueden deshacer.
/// Sin dependencias de red ni de interfaz.
/// </summary>
public sealed class ConversationContext
{
    private sealed record Snapshot(List<Section> Sections, int NextId, List<string> TopicStack);

    private readonly ContextOptions _options;
    private List<Section> _sections = [];
    private List<string> _topics = [];
    private int _nextId = 1;
    private readonly Stack<Snapshot> _undo = new();

    public ConversationContext(ContextOptions? options = null) => _options = options ?? new ContextOptions();

    /// <summary>
    /// Quita la última sección si es <paramref name="id"/> (un mensaje cuya petición falló). El id no se reutiliza.
    /// No entra en el historial de deshacer: no es una orden de la IA.
    /// </summary>
    public bool RemoveLast(int id)
    {
        if (_sections.Count == 0 || _sections[^1].Id != id) return false;
        _sections.RemoveAt(_sections.Count - 1);
        return true;
    }

    /// <summary>Todas las secciones, en el orden de la conversación (incluidas las sustituidas y retiradas).</summary>
    public IReadOnlyList<Section> All => _sections;

    /// <summary>Las que se envían al modelo.</summary>
    public IEnumerable<Section> Active => _sections.Where(s => s.IsActive);

    /// <summary>Hilo etiquetado actual (el de más arriba de la pila), o null.</summary>
    public string? CurrentTopic => _topics.Count > 0 ? _topics[^1] : null;

    public bool CanUndo => _undo.Count > 0;

    /// <summary>Estimación aproximada de tokens de las secciones activas (4 caracteres por token).</summary>
    public int ActiveTokens => Active.Sum(s => EstimateTokens(s.Text));

    public static int EstimateTokens(string text) => (text.Length + 3) / 4;

    public Section? Find(int id) => _sections.FirstOrDefault(s => s.Id == id);

    /// <summary>Añade una sección al final con el hilo actual como etiqueta (si no se indica otra).</summary>
    public Section Add(SectionRole role, string text, string? topic = null)
    {
        var s = new Section(_nextId++, role, text, topic ?? CurrentTopic);
        _sections.Add(s);
        return s;
    }

    /// <summary>
    /// Restaura una sección retirada, o una sustituida (junto con todas las que cubría su resumen, que se retira).
    /// Si el resumen ya fue sustituido por otro, hay que restaurar antes ese.
    /// </summary>
    public bool Restore(int id)
    {
        var s = Find(id);
        if (s is null || s.IsActive) return false;

        if (s.State == SectionState.Dropped)
        {
            Checkpoint();
            _sections = _sections.Select(x => x.Id == id ? x with { State = SectionState.Active } : x).ToList();
            return true;
        }

        var group = _sections.Where(x => x.IsActive && x.Replaces?.Contains(id) == true).ToList();
        if (group.Count == 0) return false;
        var originals = group[0].Replaces!.ToHashSet();
        var groupIds = group.Select(x => x.Id).ToHashSet();
        Checkpoint();
        _sections = _sections.Select(x =>
            groupIds.Contains(x.Id) ? x with { State = SectionState.Dropped } :
            originals.Contains(x.Id) ? x with { State = SectionState.Active, ReplacedBy = null } : x).ToList();
        return true;
    }

    /// <summary>Deshace el último bloque aplicado (o la última restauración).</summary>
    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var snap = _undo.Pop();
        _sections = snap.Sections;
        _nextId = snap.NextId;
        _topics = snap.TopicStack;
        return true;
    }

    /// <summary>Aplica un bloque de órdenes en orden. Si alguna es inválida no se aplica ninguna y se devuelven los errores.</summary>
    public ApplyResult Apply(IReadOnlyList<ContextCommand> commands)
    {
        int before = ActiveTokens;
        var snap = TakeSnapshot();
        var errors = new List<string>();

        for (int i = 0; i < commands.Count && errors.Count == 0; i++)
        {
            var err = Execute(commands[i]);
            if (err is not null) errors.Add($"Orden {i + 1}: {err}");
        }

        if (errors.Count > 0)
        {
            _sections = snap.Sections;
            _nextId = snap.NextId;
            _topics = snap.TopicStack;
            return new ApplyResult(false, errors, before, before);
        }
        _undo.Push(snap);
        return new ApplyResult(true, errors, before, ActiveTokens);
    }

    private Snapshot TakeSnapshot() => new([.. _sections], _nextId, [.. _topics]);

    private void Checkpoint() => _undo.Push(TakeSnapshot());

    private int? LastUserId => _options.ProtectLastUserSection
        ? _sections.LastOrDefault(s => s.IsActive && s.Role == SectionRole.User)?.Id
        : null;

    /// <summary>Comprueba que la IA puede tocar la sección; devuelve el error o null.</summary>
    private string? CheckTouchable(int id)
    {
        var s = Find(id);
        if (s is null) return $"la sección #{id} no existe";
        if (!s.IsActive) return $"la sección #{id} ya no está activa";
        if (s.Pinned) return $"la sección #{id} está fijada";
        if (id == LastUserId) return $"la sección #{id} es la petición actual del usuario";
        return null;
    }

    private string? CheckIds(IReadOnlyList<int> ids)
    {
        if (ids.Count == 0) return "no se indica ninguna sección";
        if (ids.Distinct().Count() != ids.Count) return "hay ids repetidos";
        foreach (var id in ids)
        {
            var e = CheckTouchable(id);
            if (e is not null) return e;
        }
        return null;
    }

    private string? Execute(ContextCommand cmd)
    {
        switch (cmd)
        {
            case ReplaceCommand r: return Replace(r);
            case RewriteCommand w:
            {
                if (string.IsNullOrWhiteSpace(w.Text)) return "rewrite: el texto está vacío";
                var e = CheckTouchable(w.Id);
                if (e is not null) return "rewrite: " + e;
                _sections = _sections.Select(s => s.Id == w.Id ? s with { Text = w.Text } : s).ToList();
                return null;
            }
            case DropCommand d:
            {
                var e = CheckIds(d.Ids);
                if (e is not null) return "drop: " + e;
                var set = d.Ids.ToHashSet();
                _sections = _sections.Select(s => set.Contains(s.Id) ? s with { State = SectionState.Dropped } : s).ToList();
                return null;
            }
            case PinCommand p:
            {
                if (p.Ids.Count == 0) return "pin: no se indica ninguna sección";
                foreach (var id in p.Ids)
                {
                    var s = Find(id);
                    if (s is null) return $"pin: la sección #{id} no existe";
                    if (!s.IsActive) return $"pin: la sección #{id} ya no está activa";
                }
                var set = p.Ids.ToHashSet();
                _sections = _sections.Select(s => set.Contains(s.Id) ? s with { Pinned = p.Pinned } : s).ToList();
                return null;
            }
            case PushTopicCommand t:
                if (string.IsNullOrWhiteSpace(t.Topic)) return "push_topic: la etiqueta está vacía";
                _topics.Add(t.Topic.Trim());
                return null;
            case PopTopicCommand t: return PopTopic(t);
            default: return "orden desconocida";
        }
    }

    private string? Replace(ReplaceCommand r)
    {
        var e = CheckIds(r.Ids);
        if (e is not null) return "replace: " + e;
        if (r.With.Count == 0) return "replace: falta la sección nueva (para retirar sin sustituir usa drop)";
        if (r.With.Any(n => string.IsNullOrWhiteSpace(n.Text))) return "replace: una sección nueva tiene el texto vacío";

        var set = r.Ids.ToHashSet();
        int firstIndex = _sections.FindIndex(s => set.Contains(s.Id));
        var created = r.With.Select(n => new Section(_nextId++, n.Role, n.Text, n.Topic, Replaces: r.Ids)).ToList();
        // Las sustituidas conservan su sitio; el enlace ReplacedBy apunta a la primera sección nueva.
        var result = new List<Section>(_sections.Count + created.Count);
        for (int i = 0; i < _sections.Count; i++)
        {
            if (i == firstIndex) result.AddRange(created);
            var s = _sections[i];
            result.Add(set.Contains(s.Id) ? s with { State = SectionState.Replaced, ReplacedBy = created[0].Id } : s);
        }
        _sections = result;
        return null;
    }

    private string? PopTopic(PopTopicCommand t)
    {
        if (_topics.Count == 0) return "pop_topic: no hay ningún hilo abierto";
        if (string.IsNullOrWhiteSpace(t.Conclusion)) return "pop_topic: falta la conclusión";
        var topic = _topics[^1];
        _topics.RemoveAt(_topics.Count - 1);

        var ids = _sections.Where(s => s.IsActive && !s.Pinned && s.Topic == topic && s.Id != LastUserId)
                           .Select(s => s.Id).ToList();
        if (ids.Count == 0) return null; // hilo vacío: nada que sustituir
        return Replace(new ReplaceCommand(ids, [new NewSection(t.Conclusion, SectionRole.Summary, topic)]));
    }
}
