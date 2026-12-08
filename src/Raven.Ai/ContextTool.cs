using Como.Chat;

namespace Raven.Ai;

/// <summary>La herramienta <c>context</c>: sus argumentos son directamente <c>{ "context": [ ...órdenes... ] }</c>.</summary>
public static class ContextTool
{
    public const string Name = "context";

    public static readonly ToolSpec Spec = new(
        Name,
        "Manage the conversation context: replace, rewrite, drop or pin sections by id. Call it after your answer.",
        """
        {"type":"object","properties":{"context":{"type":"array","items":{"type":"object","properties":{
          "op":{"type":"string","enum":["replace","rewrite","drop","pin","unpin","push_topic","pop_topic"]},
          "ids":{"type":"array","items":{"type":"integer"}},
          "id":{"type":"integer"},
          "text":{"type":"string"},
          "with":{"type":"array","items":{"type":"object","properties":{
            "text":{"type":"string"},
            "role":{"type":"string","enum":["summary","assistant","user"]},
            "topic":{"type":"string"}},"required":["text"]}},
          "topic":{"type":"string"},
          "conclusion":{"type":"string"}},"required":["op"]}}},"required":["context"]}
        """);
}
