namespace Raven.Behavior;

/// <summary>
/// Cuándo toca pensar. La espera entre pensamientos va de <see cref="Min"/> a <see cref="Max"/> (mínimo fijo y el resto al azar,
/// p. ej. «de 2 a 3 segundos»: dos seguros y hasta uno más) y <b>se cuenta desde que termina</b> el pensamiento anterior:
/// lo que tarda en pensarse no cuenta.
/// </summary>
public sealed class ThoughtScheduler
{
    private readonly Func<double> _random;
    private DateTimeOffset? _due;
    private bool _running;
    private bool _enabled;

    public ThoughtScheduler(Func<double>? random = null) => _random = random ?? Random.Shared.NextDouble;

    public TimeSpan Min { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan Max { get; set; } = TimeSpan.FromSeconds(180);

    public bool Running => _running;

    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value) return;
            _enabled = value;
            _due = null;   // al activar se programa desde el primer Tick
        }
    }

    /// <summary>Próximo instante programado (null si desactivado o aún sin programar).</summary>
    public DateTimeOffset? Due => _due;

    /// <summary>Tope de lo que un guion puede alejar el próximo pensamiento.</summary>
    public TimeSpan MaxPostpone { get; set; } = TimeSpan.FromMinutes(10);

    private TimeSpan _extra;

    /// <summary>
    /// Alarga la espera hasta el próximo pensamiento. Solo suma: un valor negativo o cero no hace nada y la cadencia
    /// mínima nunca baja. Si hay un pensamiento en marcha, se aplica al programar el siguiente.
    /// </summary>
    public void Postpone(TimeSpan extra, DateTimeOffset now)
    {
        if (extra <= TimeSpan.Zero) return;
        if (_running || _due is null) { _extra += extra; return; }
        _due = Cap(_due.Value + extra, now);
    }

    private DateTimeOffset Cap(DateTimeOffset due, DateTimeOffset now) => due > now + MaxPostpone ? now + MaxPostpone : due;

    /// <summary>¿Hay que empezar un pensamiento ahora? La primera vez que se pregunta con el avatar activo solo programa.</summary>
    public bool ShouldStart(DateTimeOffset now)
    {
        if (!_enabled || _running) return false;
        if (_due is null) { Schedule(now); return false; }
        return now >= _due;
    }

    public void Begin() => _running = true;

    /// <summary>Terminó el pensamiento (o falló): la espera hasta el siguiente cuenta desde <paramref name="now"/>.</summary>
    public void End(DateTimeOffset now)
    {
        _running = false;
        Schedule(now);
    }

    private void Schedule(DateTimeOffset now)
    {
        var min = Min < TimeSpan.Zero ? TimeSpan.Zero : Min;
        var max = Max < min ? min : Max;
        _due = Cap(now + min + (max - min) * Math.Clamp(_random(), 0, 1) + _extra, now);
        _extra = TimeSpan.Zero;
    }
}
