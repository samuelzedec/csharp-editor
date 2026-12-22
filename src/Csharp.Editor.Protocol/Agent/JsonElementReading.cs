using System.Text.Json;

namespace Csharp.Editor.Protocol.Agent;

/// <summary>Leitura tolerante de JSON de formato aberto: propriedade ausente ou de outro tipo vira nulo.</summary>
internal static class JsonElementReading
{
    extension(JsonElement element)
    {
        public string? String(string name) => element.Property(name, JsonValueKind.String)?.GetString();

        public JsonElement? Object(string name) => element.Property(name, JsonValueKind.Object);

        public double? Number(string name) => element.Property(name, JsonValueKind.Number)?.GetDouble();

        public bool Boolean(string name) => element.Property(name, JsonValueKind.True) is not null;

        private JsonElement? Property(string name, JsonValueKind kind) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == kind ? value : null;
    }
}