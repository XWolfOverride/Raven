namespace Raven.Behavior;

/// <summary>
/// Un pensamiento del avatar en reposo. <c>Say</c>: lo que diría en un bocadillo (null = se lo guarda);
/// <c>Urge</c> (0..1): lo que le apetece decirlo; <c>Remember</c>: pasa a formar parte del contexto de la conversación;
/// <c>Animation</c>: nombre de una animación de la biblioteca (opcional).
/// </summary>
public sealed record Thought(DateTimeOffset At, string Text, Emotion Emotion, string? Say, string? Animation, bool Remember, double Urge, string? Script = null);

/// <summary>Los últimos pensamientos, para que no se repita y para mostrarlos.</summary>
public sealed class ThoughtLog
{
    private readonly List<Thought> _items = [];
    private readonly int _capacity;

    public ThoughtLog(int capacity = 50) => _capacity = Math.Max(1, capacity);

    public void Add(Thought t)
    {
        lock (_items)
        {
            _items.Add(t);
            if (_items.Count > _capacity) _items.RemoveAt(0);
        }
    }

    public IReadOnlyList<Thought> Recent(int n)
    {
        lock (_items) return [.. _items.TakeLast(Math.Max(0, n))];
    }
}
