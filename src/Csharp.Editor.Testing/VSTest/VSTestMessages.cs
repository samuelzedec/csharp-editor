using System.Text.Json;
using System.Text.Json.Serialization;

namespace Csharp.Editor.Testing.VSTest;

/// <summary>Tipos de mensagem do modo de design (<c>Microsoft.TestPlatform.CommunicationUtilities.MessageType</c>).</summary>
internal static class VSTestMessageTypes
{
    public const string SessionConnected = "TestSession.Connected";
    public const string ProtocolVersion = "ProtocolVersion";
    public const string SessionMessage = "TestSession.Message";
    public const string SessionTerminate = "TestSession.Terminate";
    public const string DiscoveryStart = "TestDiscovery.Start";
    public const string TestFound = "TestDiscovery.TestFound";
    public const string DiscoveryCompleted = "TestDiscovery.Completed";
    public const string RunAllWithDefaultHost = "TestExecution.RunAllWithDefaultHost";
    public const string StatsChange = "TestExecution.StatsChange";
    public const string ExecutionCompleted = "TestExecution.Completed";
    public const string Abort = "TestExecution.Abort";
}

/// <summary>Uma mensagem recebida: o tipo e o payload ainda em JSON.</summary>
internal sealed record VSTestMessage(string MessageType, JsonElement Payload);

internal sealed class VSTestDiscoveryPayload
{
    public required IReadOnlyList<string> Sources { get; init; }
    public required string RunSettings { get; init; }
}

/// <summary>Execução de fontes inteiras (<see cref="Sources"/>) ou de casos já descobertos (<see cref="TestCases"/>).</summary>
internal sealed class VSTestRunPayload
{
    public IReadOnlyList<string>? Sources { get; init; }
    public IReadOnlyList<JsonElement>? TestCases { get; init; }
    public required string RunSettings { get; init; }
    public bool KeepAlive { get; init; }
    public bool DebuggingEnabled { get; init; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(VSTestDiscoveryPayload))]
[JsonSerializable(typeof(VSTestRunPayload))]
[JsonSerializable(typeof(int))]
internal sealed partial class VSTestJsonContext : JsonSerializerContext;