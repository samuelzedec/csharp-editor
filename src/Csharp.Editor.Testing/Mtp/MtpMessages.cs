using System.Text.Json;
using System.Text.Json.Serialization;

namespace Csharp.Editor.Testing.Mtp;

internal static class MtpMethods
{
    public const string Initialize = "initialize";
    public const string DiscoverTests = "testing/discoverTests";
    public const string RunTests = "testing/runTests";
    public const string TestUpdates = "testing/testUpdates/tests";
    public const string Log = "client/log";
    public const string Telemetry = "telemetry/update";
    public const string Exit = "exit";
}

internal sealed class MtpInitializeParams
{
    public required int ProcessId { get; init; }
    public required MtpClientInfo ClientInfo { get; init; }
    public MtpClientCapabilities Capabilities { get; init; } = new();
}

internal sealed class MtpClientInfo
{
    public required string Name { get; init; }
    public required string Version { get; init; }
}

internal sealed class MtpClientCapabilities
{
    public MtpTestingCapabilities Testing { get; init; } = new();
}

internal sealed class MtpTestingCapabilities
{
    public bool DebuggerProvider { get; init; }
}

internal sealed class MtpRunParams
{
    public required string RunId { get; init; }

    /// <summary>Subconjunto a executar; ausente executa tudo.</summary>
    public IReadOnlyList<MtpNodeReference>? Tests { get; init; }
}

/// <summary>Referência mínima a um nó pedida pelo protocolo: <c>uid</c> e <c>display-name</c>.</summary>
internal sealed class MtpNodeReference
{
    [JsonPropertyName("uid")]
    public required string Uid { get; init; }

    [JsonPropertyName("display-name")]
    public required string DisplayName { get; init; }
}

internal sealed class MtpTestUpdatesParams
{
    public string? RunId { get; init; }

    /// <summary><see langword="null"/> marca o fim das atualizações do pedido.</summary>
    public IReadOnlyList<MtpNodeChange>? Changes { get; init; }
}

internal sealed class MtpNodeChange
{
    public JsonElement Node { get; init; }
}

internal sealed class MtpLogParams
{
    public string? Level { get; init; }
    public string? Message { get; init; }
}

internal sealed class MtpEmpty;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MtpInitializeParams))]
[JsonSerializable(typeof(MtpRunParams))]
[JsonSerializable(typeof(MtpTestUpdatesParams))]
[JsonSerializable(typeof(MtpLogParams))]
[JsonSerializable(typeof(MtpEmpty))]
[JsonSerializable(typeof(JsonElement))]
internal sealed partial class MtpJsonContext : JsonSerializerContext;