using Como.Chat;
using Raven.Context;

namespace Raven.Ai;

/// <summary>Convierte las secciones activas en los mensajes de la petición, cada una con su cabecera de id.</summary>
public static class ContextRequestBuilder
{
    /// <summary>
    /// Las secciones consecutivas del mismo lado se unen en un solo mensaje (los servicios exigen o prefieren que
    /// alternen). Los resúmenes viajan del lado de la IA (del usuario solo si abren la conversación).
    /// </summary>
    public static List<ChatMessage> Build(ConversationContext context, bool includeIds = true)
    {
        var list = new List<ChatMessage>();
        foreach (var s in context.Active)
        {
            // Los resúmenes van del lado de la IA (son «lo que ya se dijo»); pegados a un mensaje de usuario, un modelo
            // pequeño los toma por parte de la pregunta y los repite. Si abren la conversación, del lado del usuario.
            var role = s.Role == SectionRole.User || (s.Role == SectionRole.Summary && list.Count == 0)
                ? ChatRole.User : ChatRole.Assistant;
            var text = includeIds ? ContextRenderer.Format(s)
                : s.Role == SectionRole.Summary ? "Summary of an earlier part of the conversation: " + s.Text : s.Text;
            if (list.Count > 0 && list[^1].Role == role)
                list[^1] = list[^1] with { Text = list[^1].Text + "\n\n" + text };
            else
                list.Add(new ChatMessage(role, text));
        }
        return list;
    }
}
