using System.Collections;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Csharp.Editor.App.Features.Settings;

/// <summary>
/// Lista de textos com igualdade por valor: mantém <see cref="UserSettings"/> comparável (o serviço só grava e
/// avisa quando algo mudou). No JSON é um array comum.
/// </summary>
[JsonConverter(typeof(TextListConverter))]
internal sealed class TextList(IEnumerable<string> items) : IReadOnlyList<string>, IEquatable<TextList>
{
    public static readonly TextList Empty = new([]);

    private readonly string[] _items = [.. items];

    public int Count => _items.Length;

    public string this[int index] => _items[index];

    public bool Equals(TextList? other) => other is not null && _items.AsSpan().SequenceEqual(other._items);

    public override bool Equals(object? obj) => Equals(obj as TextList);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var item in _items)
            hash.Add(item, StringComparer.Ordinal);

        return hash.ToHashCode();
    }

    public override string ToString() => $"[{string.Join(", ", _items)}]";

    public IEnumerator<string> GetEnumerator() => ((IEnumerable<string>)_items).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal sealed class TextListConverter : JsonConverter<TextList>
{
    public override TextList Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return TextList.Empty;
        }

        List<string> items = [];
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String)
                items.Add(reader.GetString()!);
            else
                reader.Skip();
        }

        return new TextList(items);
    }

    public override void Write(Utf8JsonWriter writer, TextList value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var item in value)
            writer.WriteStringValue(item);

        writer.WriteEndArray();
    }
}