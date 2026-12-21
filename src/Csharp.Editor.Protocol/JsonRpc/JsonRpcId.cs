using System.Text.Json;
using System.Text.Json.Serialization;

namespace Csharp.Editor.Protocol.JsonRpc;

/// <summary>
/// Id de mensagem JSON-RPC: número ou texto. O cliente sempre gera números; o servidor pode usar os dois.
/// </summary>
[JsonConverter(typeof(JsonRpcIdConverter))]
public readonly record struct JsonRpcId
{
    public long? Number { get; }
    public string? Text { get; }

    public JsonRpcId(long number) => Number = number;
    public JsonRpcId(string text) => Text = text;

    public override string ToString() => Number?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? Text ?? string.Empty;

    internal void WriteTo(Utf8JsonWriter writer)
    {
        if (Number is { } number)
            writer.WriteNumberValue(number);
        else
            writer.WriteStringValue(Text);
    }
}

internal sealed class JsonRpcIdConverter : JsonConverter<JsonRpcId>
{
    public override JsonRpcId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.Number => new JsonRpcId(reader.GetInt64()),
            JsonTokenType.String => new JsonRpcId(reader.GetString()!),
            _ => throw new JsonException($"Id JSON-RPC inválido: {reader.TokenType}."),
        };

    public override void Write(Utf8JsonWriter writer, JsonRpcId value, JsonSerializerOptions options) => value.WriteTo(writer);
}
