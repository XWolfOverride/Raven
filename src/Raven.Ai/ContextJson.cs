namespace Raven.Ai;

/// <summary>Saca el primer objeto JSON de un texto cualquiera (con prosa, vallas de código…), como suelen contestar los modelos pequeños.</summary>
public static class ContextJson
{
    /// <summary>Primer <c>{ … }</c> con llaves equilibradas (respetando cadenas y escapes), o null.</summary>
    public static string? ExtractObject(string text)
    {
        for (int start = text.IndexOf('{'); start >= 0; start = text.IndexOf('{', start + 1))
        {
            int depth = 0;
            bool inString = false, escape = false;
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (escape) escape = false;
                    else if (c == '\\') escape = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') inString = true;
                else if (c == '{') depth++;
                else if (c == '}' && --depth == 0) return text.Substring(start, i - start + 1);
            }
            // sin cierre desde este '{': probar con el siguiente
        }
        return null;
    }
}
