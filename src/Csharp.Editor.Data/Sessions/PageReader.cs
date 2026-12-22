using System.Data.Common;

using Csharp.Editor.Core.Data;
using Csharp.Editor.Data.Engines;

namespace Csharp.Editor.Data.Sessions;

/// <summary>Lê páginas de um cursor aberto, com teto de linhas e de tamanho.</summary>
internal static class PageReader
{
    public static IReadOnlyList<ResultColumn> Columns(DbDataReader reader, SqlDialect dialect)
    {
        List<ResultColumn> columns = [];
        for (var ordinal = 0; ordinal < reader.FieldCount; ordinal++)
        {
            var dataType = reader.GetDataTypeName(ordinal);
            columns.Add(new ResultColumn(reader.GetName(ordinal), dataType, dialect.TypeOf(dataType)));
        }

        return columns;
    }

    /// <summary>
    /// Até <paramref name="pageSize"/> linhas. <see cref="ResultPage.HasMore"/> sai de uma leitura a mais, que fica
    /// em <paramref name="lookahead"/> e abre a próxima página.
    /// </summary>
    public static async Task<ResultPage> ReadAsync(
        DbDataReader reader,
        IReadOnlyList<ResultColumn> columns,
        int pageSize,
        IDatabaseEngine engine,
        KeptValues kept,
        Lookahead lookahead,
        CancellationToken cancellationToken)
    {
        var valuesId = Guid.NewGuid().ToString("n");
        List<string?[]> rows = [];
        List<CellTruncation> truncated = [];
        long bytes = 0;
        var hitSizeLimit = false;

        void Add(ReadRow row)
        {
            var index = rows.Count;
            rows.Add(row.Values);
            foreach (var cut in row.Cuts)
            {
                truncated.Add(new CellTruncation(index, cut.Column, cut.Length));
                if (cut.Full is { } full)
                    kept.Keep(valuesId, index, cut.Column, full);
            }

            bytes += row.Values.Sum(value => (long)(value?.Length ?? 0) * 2);
        }

        if (lookahead.Row is { } pending)
        {
            lookahead.Row = null;
            Add(pending);
        }

        while (rows.Count < pageSize)
        {
            if (bytes >= Limits.PageBytes)
            {
                hitSizeLimit = true;
                break;
            }

            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                return Page(more: false);

            Add(Read(reader, columns, engine));
        }

        if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            lookahead.Row = Read(reader, columns, engine);
            return Page(more: true);
        }

        return Page(more: false);

        ResultPage Page(bool more) =>
            new(rows, truncated, more, hitSizeLimit && more) { ValuesId = truncated.Count > 0 ? valuesId : null };
    }

    private static ReadRow Read(DbDataReader reader, IReadOnlyList<ResultColumn> columns, IDatabaseEngine engine)
    {
        var values = new string?[columns.Count];
        List<CutCell> cuts = [];
        for (var ordinal = 0; ordinal < columns.Count; ordinal++)
        {
            var cell = engine.Read(reader, ordinal, columns[ordinal], Limits.CellCharsFor(columns[ordinal]));
            values[ordinal] = cell.Text;
            if (cell.Truncated)
                cuts.Add(new CutCell(ordinal, cell.FullLength, cell.Full));
        }

        return new ReadRow(values, cuts);
    }
}

internal sealed record CutCell(int Column, long? Length, string? Full);

internal sealed record ReadRow(string?[] Values, IReadOnlyList<CutCell> Cuts);

/// <summary>A linha lida a mais para saber se há outra página.</summary>
internal sealed class Lookahead
{
    public ReadRow? Row { get; set; }
}

/// <summary>Valores inteiros das células cortadas, para o painel de valor. Os mais antigos saem quando passa do teto.</summary>
internal sealed class KeptValues
{
    private readonly Lock _gate = new();
    private readonly Dictionary<(string ValuesId, int Row, int Column), string> _values = [];
    private readonly Queue<(string ValuesId, int Row, int Column)> _order = [];
    private long _chars;

    public void Keep(string valuesId, int row, int column, string value)
    {
        lock (_gate)
        {
            var key = (valuesId, row, column);
            if (!_values.TryAdd(key, value))
                return;

            _order.Enqueue(key);
            _chars += value.Length;
            while (_chars > Limits.KeptValueChars && _order.TryDequeue(out var oldest))
            {
                if (_values.Remove(oldest, out var removed))
                    _chars -= removed.Length;
            }
        }
    }

    public string? Find(string valuesId, int row, int column)
    {
        lock (_gate)
            return _values.GetValueOrDefault((valuesId, row, column));
    }
}