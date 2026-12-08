namespace Raven.Ai;

/// <summary>Texto que se añade al prompt de sistema para que la IA gestione su propio contexto.</summary>
public static class ContextPrompt
{
    private const string Common = """
        ## Conversation context

        The conversation you receive is a list of sections. Every section starts with a header such as
        `[#14 user]`, `[#15 assistant]` or `[#8 summary topic:legal]`. The number is the section id: it is stable
        and never reused. Do NOT write these headers in your own replies; the client adds them.

        You can keep the context short and clean with context commands. Compact often and early: do not wait for
        the context to be large. Typical cases:
        - A side discussion is over and we go back to the main subject: replace all its sections with ONE short
          summary that keeps only the conclusions, decisions, facts and open questions that still matter.
        - A section is long or verbose and a shorter version says the same: rewrite it.
        - Failed attempts, noise or repeated content: drop it.
        - Something that must never be summarised or removed: pin it.

        Commands (each one is an object with "op"):
        - {"op":"replace","ids":[31,32,33],"with":[{"text":"..."}]}   replace 1..n sections by 1..n new ones
          (optional "role": "summary" (default) | "assistant" | "user", optional "topic")
        - {"op":"rewrite","id":12,"text":"..."}   new text, same id
        - {"op":"drop","ids":[40]}
        - {"op":"pin","ids":[3]} / {"op":"unpin","ids":[3]}
        - {"op":"push_topic","topic":"legal"}   start a side topic: new sections get this label
        - {"op":"pop_topic","conclusion":"..."}   end it: every active section of the topic becomes one summary

        Rules: you cannot touch pinned sections or the user's current request (the last user section). A summary
        must be self-contained, because the original text will no longer be sent to you (the user can still see
        and restore it). If a block of commands contains an error, none of it is applied and you are told why.
        Do not mention sections, ids or commands to the user unless they ask.
        """;

    /// <summary>Con herramientas: la IA llama a <c>context</c> al final de su respuesta, después del texto.</summary>
    public static string ForTool => Common + """


        Send the commands by calling the `context` tool, AFTER writing your normal answer to the user
        (always write the answer; the tool call is not the answer).
        """;

    /// <summary>Sin herramientas (modelos locales pequeños): un bloque al final del texto.</summary>
    public static string ForBlock => Common + """


        Send the commands as a JSON object inside a block at the very end of your answer, AFTER the normal text:
        <raven-context>{"context":[{"op":"drop","ids":[40]}]}</raven-context>
        Use the block only when you want to change the context; never put it inside code fences.
        """;
}
