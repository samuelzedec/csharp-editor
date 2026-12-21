using System.Text.Json.Serialization;

namespace Csharp.Editor.UnitTests.Protocol.Infrastructure;

internal sealed class EchoParams
{
    public string Text { get; init; } = string.Empty;
}

internal sealed class EchoResult
{
    public string Text { get; init; } = string.Empty;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(EchoParams))]
[JsonSerializable(typeof(EchoResult))]
internal sealed partial class TestJsonContext : JsonSerializerContext;