using System.Text.Json.Serialization;

namespace Raven.App;

/// <summary>Una sección del contexto tal como la ve la interfaz.</summary>
public sealed record SectionDto(
    int Id, string Role, string Text, string? Topic, string State, bool Pinned, int? ReplacedBy, int[]? Replaces);

/// <summary>Todo lo que la interfaz necesita para pintarse.</summary>
public sealed record StateDto(
    SectionDto[] Sections, int ActiveTokens, bool CanUndo, bool Busy, string Phase,
    string Connector, string Model, string Mode, string? Notice);

/// <summary>Ajustes editables. <c>ApiKey</c> solo viaja de la interfaz a C# (al leer va vacía y <c>HasApiKey</c> dice si hay).</summary>
public sealed record SettingsDto(
    string Connector, string Model, string BaseUrl, string ApiKey, bool HasApiKey, string Mode, int MinTokens);

public sealed record ConnectorInfoDto(string Id, bool HasBaseUrl);

/// <summary>Estado del avatar de escritorio.</summary>
public sealed record AvatarStateDto(bool Open, string Path, string? Error, bool Supported, string Renderer);

/// <summary>Una personalidad predefinida.</summary>
public sealed record PresetDto(string Name, double Playful, double Serious, double Temper, double Talkative, double Mischief, double Kindness);

/// <summary>Personalidad, pensamientos y mirada del avatar. <c>Paid</c> avisa de que un conector de pago gastaría tokens al pensar.</summary>
public sealed record BehaviorDto(
    bool Thoughts, int MinSeconds, int MaxSeconds, string Preset,
    double Playful, double Serious, double Temper, double Talkative, double Mischief, double Kindness,
    string Notes, string Activity, bool FollowCursor, bool Paid, string[] Recent, PresetDto[] Presets, string Script, bool StartHidden);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(BehaviorDto))]
[JsonSerializable(typeof(SectionDto))]
[JsonSerializable(typeof(SectionDto[]))]
[JsonSerializable(typeof(StateDto))]
[JsonSerializable(typeof(SettingsDto))]
[JsonSerializable(typeof(ConnectorInfoDto[]))]
[JsonSerializable(typeof(AvatarStateDto))]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(string))]
internal partial class RavenJson : JsonSerializerContext;
