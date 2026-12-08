using System.Text;

namespace Raven.Ai;

/// <summary>
/// Filtro para el modo sin herramientas: deja pasar el texto de la IA y retiene los bloques
/// <c>&lt;raven-context&gt;…&lt;/raven-context&gt;</c> (que no se muestran). Funciona con el texto llegando en trozos
/// de cualquier tamaño, también si una etiqueta queda partida entre dos trozos.
/// </summary>
public sealed class ContextBlockFilter
{
    public const string Open = "<raven-context>";
    public const string Close = "</raven-context>";

    private readonly StringBuilder _buf = new();
    private readonly StringBuilder _block = new();
    private bool _inBlock;

    /// <summary>Contenido de cada bloque cerrado, en orden.</summary>
    public List<string> Blocks { get; } = [];

    /// <summary>El texto terminó con un bloque sin cerrar (se descarta).</summary>
    public bool Unclosed { get; private set; }

    public void Feed(string chunk, Action<string> emit)
    {
        _buf.Append(chunk);
        while (true)
        {
            var s = _buf.ToString();
            if (!_inBlock)
            {
                int i = s.IndexOf(Open, StringComparison.Ordinal);
                if (i >= 0)
                {
                    if (i > 0) emit(s[..i]);
                    _buf.Clear().Append(s[(i + Open.Length)..]);
                    _inBlock = true;
                    continue;
                }
                int keep = PartialSuffix(s, Open);
                if (s.Length - keep > 0) emit(s[..(s.Length - keep)]);
                _buf.Clear().Append(s[(s.Length - keep)..]);
                return;
            }
            else
            {
                int i = s.IndexOf(Close, StringComparison.Ordinal);
                if (i >= 0)
                {
                    _block.Append(s[..i]);
                    Blocks.Add(_block.ToString().Trim());
                    _block.Clear();
                    _buf.Clear().Append(s[(i + Close.Length)..]);
                    _inBlock = false;
                    continue;
                }
                int keep = PartialSuffix(s, Close);
                _block.Append(s[..(s.Length - keep)]);
                _buf.Clear().Append(s[(s.Length - keep)..]);
                return;
            }
        }
    }

    /// <summary>Al terminar el texto: suelta lo retenido que no era una etiqueta.</summary>
    public void Flush(Action<string> emit)
    {
        if (_inBlock) Unclosed = true;
        else if (_buf.Length > 0) emit(_buf.ToString());
        _buf.Clear();
        _block.Clear();
        _inBlock = false;
    }

    /// <summary>Longitud del sufijo más largo de <paramref name="s"/> que es prefijo propio de <paramref name="tag"/>.</summary>
    private static int PartialSuffix(string s, string tag)
    {
        for (int len = Math.Min(s.Length, tag.Length - 1); len > 0; len--)
            if (s.AsSpan(s.Length - len).SequenceEqual(tag.AsSpan(0, len))) return len;
        return 0;
    }
}
