using System.Text.Json;
using System.Text.Json.Serialization;

namespace Csharp.Editor.Protocol.JsonRpc;

internal sealed class IncomingMessage
{
    public JsonRpcId? Id { get; init; }
    public string? Method { get; init; }
    public JsonElement? Params { get; init; }
    public JsonElement? Result { get; init; }
    public ResponseError? Error { get; init; }

    [JsonIgnore]
    public bool IsResponse => Method is null && Id is not null;

    [JsonIgnore]
    public bool IsRequest => Method is not null && Id is not null;
}

public sealed class ResponseError
{
    public int Code { get; init; }
    public string Message { get; init; } = string.Empty;
    public JsonElement? Data { get; init; }
}

internal sealed class CancelParams
{
    public JsonRpcId Id { get; init; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(IncomingMessage))]
[JsonSerializable(typeof(ResponseError))]
[JsonSerializable(typeof(CancelParams))]
[JsonSerializable(typeof(JsonRpcId))]
internal sealed partial class JsonRpcJsonContext : JsonSerializerContext;