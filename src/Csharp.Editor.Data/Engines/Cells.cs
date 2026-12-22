using System.Collections;
using System.Data.Common;
using System.Globalization;
using System.Text;

namespace Csharp.Editor.Data.Engines;

/// <summary>Valores do banco como texto, com corte para valores grandes (limites portados do OraView).</summary>
internal static class Cells
{
    /// <summary>Maior valor inteiro guardado para o painel de valor; além disso, só o começo.</summary>
    public const int FullValueLimit = 1_048_576;

    private const int ChunkChars = 16_384;

    public static CellValue Format(object? value, int maxChars) => value switch
    {
        null or DBNull => default,
        string text => Cut(text, maxChars),
        byte[] bytes => Hex(bytes, bytes.Length, maxChars),
        bool flag => new(flag ? "true" : "false", false, null, null),
        DateTime date => new(Date(date), false, null, null),
        DateTimeOffset date => new(date.ToString("yyyy-MM-dd HH:mm:ss.FFFFFFF zzz", CultureInfo.InvariantCulture), false, null, null),
        DateOnly date => new(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), false, null, null),
        TimeOnly time => new(time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture), false, null, null),
        TimeSpan span => new(span.ToString("c", CultureInfo.InvariantCulture), false, null, null),
        double number => new(number.ToString("R", CultureInfo.InvariantCulture), false, null, null),
        float number => new(number.ToString("R", CultureInfo.InvariantCulture), false, null, null),
        IFormattable formattable => Cut(formattable.ToString(null, CultureInfo.InvariantCulture), maxChars),
        IEnumerable items => Cut(List(items), maxChars),
        _ => Cut(value.ToString() ?? string.Empty, maxChars),
    };

    /// <summary>
    /// Data com hora, sempre: meia-noite também mostra a hora, para a coluna não misturar formatos. Colunas
    /// só de data chegam como <see cref="DateOnly"/>.
    /// </summary>
    public static string Date(DateTime date) =>
        date.ToString(date.Millisecond == 0 && date.Microsecond == 0 ? "yyyy-MM-dd HH:mm:ss" : "yyyy-MM-dd HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);

    public static CellValue Cut(string text, int maxChars) =>
        text.Length <= maxChars
            ? new(text, false, null, null)
            : new(text[..maxChars], true, text.Length, text.Length <= FullValueLimit ? text : text[..FullValueLimit]);

    /// <summary>Texto longo lido em pedaços, sem trazer o valor inteiro quando ele passa do teto.</summary>
    public static CellValue ReadChars(DbDataReader reader, int ordinal, int maxChars)
    {
        if (reader.IsDBNull(ordinal))
            return default;

        var builder = new StringBuilder();
        var buffer = new char[ChunkChars];
        long offset = 0;
        while (builder.Length <= FullValueLimit)
        {
            var read = reader.GetChars(ordinal, offset, buffer, 0, buffer.Length);
            if (read <= 0)
                break;

            builder.Append(buffer, 0, (int)read);
            offset += read;
        }

        var text = builder.ToString();
        if (text.Length <= maxChars)
            return new(text, false, null, null);

        var complete = text.Length <= FullValueLimit;
        return new(text[..maxChars], true, complete ? text.Length : null, complete ? text : text[..FullValueLimit]);
    }

    public static CellValue ReadBytes(DbDataReader reader, int ordinal, int maxChars)
    {
        if (reader.IsDBNull(ordinal))
            return default;

        var limit = Math.Max(1, (maxChars - 2) / 2);
        var buffer = new byte[limit + 1];
        var read = (int)reader.GetBytes(ordinal, 0, buffer, 0, buffer.Length);
        return Hex(buffer, read, maxChars);
    }

    private static CellValue Hex(byte[] bytes, int length, int maxChars)
    {
        var visible = Math.Min(length, Math.Max(1, (maxChars - 2) / 2));
        var text = "0x" + Convert.ToHexString(bytes, 0, visible);
        return visible < length ? new(text, true, null, null) : new(text, false, null, null);
    }

    private static string List(IEnumerable items)
    {
        var parts = new List<string>();
        foreach (var item in items)
            parts.Add(Format(item, int.MaxValue).Text ?? "NULL");

        return "{" + string.Join(",", parts) + "}";
    }
}