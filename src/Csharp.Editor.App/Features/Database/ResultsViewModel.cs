using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Uma instrução executada no console e o que ela devolveu.</summary>
internal sealed partial class ResultEntry(OpenConnection connection, string sql) : ObservableObject
{
    private readonly List<string?[]> _rows = [];
    private readonly HashSet<(int Row, int Column)> _truncated = [];
    private readonly List<(int FirstRow, string? ValuesId)> _pages = [];
    private IReadOnlyList<GridColumn> _columns = [];
    private double _elapsed;

    public OpenConnection Connection => connection;

    public string Sql => sql;

    /// <summary>A primeira linha da instrução, curta, para a faixa de resultados.</summary>
    public string Title { get; } = Shorten(sql);

    [ObservableProperty]
    public partial GridData? Grid { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessages))]
    public partial string? Messages { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = "executando…";

    [ObservableProperty]
    public partial bool HasMore { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGrid))]
    public partial bool IsQuery { get; private set; }

    [ObservableProperty]
    public partial bool IsRunning { get; set; } = true;

    public bool HasError => Error is not null;

    public bool HasMessages => Messages is not null;

    public bool HasGrid => IsQuery;

    internal string? ResultId { get; private set; }

    public void Apply(ExecutionResult result)
    {
        IsRunning = false;
        _elapsed = result.ElapsedMilliseconds;
        ResultId = result.ResultId;
        Messages = result.Messages.Count == 0 ? null : string.Join(Environment.NewLine, result.Messages);
        if (result.Page is { } page && result.Columns.Count > 0)
        {
            IsQuery = true;
            _columns = [.. result.Columns.Select(column => new GridColumn(column.Name, column.DataType, column.Type))];
            Append(page);
        }
        else
        {
            Summary = result.RowsAffected is { } affected
                ? $"{Lines(affected, "linha alterada", "linhas alteradas")} em {Time(_elapsed)}"
                : $"executada em {Time(_elapsed)}";
        }
    }

    public void Append(ResultPage page)
    {
        var first = _rows.Count;
        _pages.Add((first, page.ValuesId));
        _rows.AddRange(page.Rows);
        foreach (var cut in page.Truncated)
            _truncated.Add((first + cut.Row, cut.Column));

        HasMore = page.HasMore && ResultId is not null;
        if (!HasMore)
            ResultId = null;

        Grid = new GridData(_columns, [.. _rows]) { Truncated = new HashSet<(int, int)>(_truncated) };
        Summary = $"{Lines(_rows.Count, "linha", "linhas")}{(HasMore ? " (há mais)" : string.Empty)} em {Time(_elapsed)}"
            + (page.HitSizeLimit ? ". A página parou no limite de tamanho." : string.Empty);
    }

    public void Fail(string message)
    {
        IsRunning = false;
        Error = message;
        Summary = "falhou";
    }

    public void Cancelled()
    {
        IsRunning = false;
        Summary = "cancelada";
    }

    /// <summary>Página da linha, para ler o valor inteiro de uma célula cortada.</summary>
    internal (string ValuesId, int Row)? ValueSource(int row)
    {
        for (var index = _pages.Count - 1; index >= 0; index--)
        {
            if (_pages[index].FirstRow <= row)
                return _pages[index].ValuesId is { } valuesId ? (valuesId, row - _pages[index].FirstRow) : null;
        }

        return null;
    }

    internal bool IsTruncated(int row, int column) => _truncated.Contains((row, column));

    internal static string Time(double milliseconds) =>
        milliseconds < 1000
            ? $"{Math.Round(milliseconds).ToString(CultureInfo.InvariantCulture)} ms"
            : $"{(milliseconds / 1000).ToString("0.0", CultureInfo.GetCultureInfo("pt-BR"))} s";

    private static string Lines(long count, string one, string many) =>
        count == 1 ? $"1 {one}" : $"{TableTabViewModel.Number(count)} {many}";

    private static string Shorten(string sql)
    {
        var line = sql.Split('\n').Select(part => part.Trim()).FirstOrDefault(part => part.Length > 0 && !part.StartsWith("--", StringComparison.Ordinal)) ?? sql.Trim();
        return line.Length > 48 ? line[..47] + "…" : line;
    }
}

/// <summary>
/// Aba Resultados do painel de baixo: executa as instruções do console, guarda o resultado de cada uma e acompanha
/// as transações abertas (escrita sem commit) de cada conexão.
/// </summary>
internal sealed partial class ResultsViewModel(IDataClient client, IDatabaseDialogs dialogs) : ObservableObject
{
    public const int PageSize = 500;

    private readonly Dictionary<string, OpenConnection> _pending = new(StringComparer.Ordinal);
    private CancellationTokenSource? _running;

    public ObservableCollection<ResultEntry> Entries { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    public partial ResultEntry? Selected { get; set; }

    /// <summary>Célula escolhida na grade do resultado selecionado.</summary>
    public (int Row, int Column)? SelectedCell { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsRunning { get; private set; }

    /// <summary>Conexão da última execução: commit e rollback valem para ela.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingTransaction), nameof(ConnectionText))]
    public partial OpenConnection? Connection { get; private set; }

    public bool IsIdle => !IsRunning;

    partial void OnSelectedChanged(ResultEntry? value) => SelectedCell = null;

    public bool HasSelection => Selected is not null;

    public bool IsEmpty => Entries.Count == 0;

    public bool HasPendingTransaction => Connection is { } connection && _pending.ContainsKey(connection.ConnectionId);

    public string? ConnectionText => Connection?.Profile.Name;

    /// <summary>Para a barra de status: onde há escrita esperando commit.</summary>
    public string? TransactionText => _pending.Count switch
    {
        0 => null,
        1 => $"Transação aberta em {_pending.Values.First().Profile.Name}",
        var count => $"Transações abertas em {count} conexões",
    };

    public IReadOnlyCollection<OpenConnection> PendingTransactions => _pending.Values;

    public System.Windows.Input.ICommand? CancelCommand { get; set; }

    public System.Windows.Input.ICommand? CommitCommand { get; set; }

    public System.Windows.Input.ICommand? RollbackCommand { get; set; }

    public System.Windows.Input.ICommand? FetchMoreCommand { get; set; }

    /// <summary>Executa as instruções em ordem e para na primeira que falhar. Uma execução nova substitui a anterior.</summary>
    public async Task RunAsync(OpenConnection connection, IReadOnlyList<string> statements, CancellationToken cancellationToken)
    {
        if (statements.Count == 0 || IsRunning)
            return;

        using var running = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _running = running;
        IsRunning = true;
        Connection = connection;
        Entries.Clear();
        OnPropertyChanged(nameof(IsEmpty));
        try
        {
            foreach (var sql in statements)
            {
                var entry = new ResultEntry(connection, sql);
                Entries.Add(entry);
                OnPropertyChanged(nameof(IsEmpty));
                Selected = entry;
                if (!await ExecuteAsync(entry, running.Token))
                    break;
            }
        }
        finally
        {
            _running = null;
            IsRunning = false;
            Selected = Entries.LastOrDefault(entry => entry.IsQuery) is { } query && !Entries.Any(entry => entry.HasError) ? query : Entries.LastOrDefault();
        }
    }

    public void Cancel() => _running?.Cancel();

    public async Task FetchMoreAsync(CancellationToken cancellationToken)
    {
        if (Selected is not { HasMore: true, ResultId: { } resultId } entry || IsRunning)
            return;

        IsRunning = true;
        try
        {
            var page = await client.FetchAsync(entry.Connection.ConnectionId, resultId, PageSize, cancellationToken);
            if (page.IsFailure)
                entry.Fail(page.Error.Message);
            else
                entry.Append(page.Value);
        }
        finally
        {
            IsRunning = false;
        }
    }

    public Task<bool> CommitAsync(OpenConnection? connection, CancellationToken cancellationToken) =>
        EndAsync(connection ?? Connection, commit: true, cancellationToken);

    public Task<bool> RollbackAsync(OpenConnection? connection, CancellationToken cancellationToken) =>
        EndAsync(connection ?? Connection, commit: false, cancellationToken);

    /// <summary>
    /// Antes de fechar o console, desconectar ou sair: com transação aberta na conexão, pergunta se confirma ou desfaz.
    /// Falso quando o usuário cancela ou o commit falha.
    /// </summary>
    public async Task<bool> ResolvePendingAsync(OpenConnection connection, string action, CancellationToken cancellationToken)
    {
        if (!_pending.ContainsKey(connection.ConnectionId))
            return true;

        return await dialogs.AskPendingTransactionAsync(connection.Profile.Name, action) switch
        {
            TransactionChoice.Commit => await CommitAsync(connection, cancellationToken),
            TransactionChoice.Rollback => await RollbackAsync(connection, cancellationToken),
            _ => false,
        };
    }

    /// <summary>Antes de fechar a solução ou a IDE: resolve cada conexão com transação aberta.</summary>
    public async Task<bool> ResolveAllPendingAsync(string action, CancellationToken cancellationToken)
    {
        foreach (var connection in _pending.Values.ToList())
        {
            if (!await ResolvePendingAsync(connection, action, cancellationToken))
                return false;
        }

        return true;
    }

    /// <summary>A conexão fechou: o servidor já desfez o que estava pendente.</summary>
    public void Forget(OpenConnection connection)
    {
        if (_pending.Remove(connection.ConnectionId))
            TransactionsChanged();

        if (Connection?.ConnectionId == connection.ConnectionId && !IsRunning)
            Connection = null;
    }

    /// <summary>O valor inteiro da célula (lido do servidor quando a grade mostra só o começo).</summary>
    public async Task<string?> CellValueAsync(int row, int column, CancellationToken cancellationToken)
    {
        if (Selected is not { Grid: { } grid } entry || row < 0 || row >= grid.Rows.Count || column < 0 || column >= grid.Columns.Count)
            return null;

        var shown = grid.Rows[row][column];
        if (!entry.IsTruncated(row, column) || entry.ValueSource(row) is not { } source)
            return shown;

        var full = await client.ReadValueAsync(entry.Connection.ConnectionId, source.ValuesId, source.Row, column, cancellationToken);
        return full.IsSuccess ? full.Value : shown;
    }

    private async Task<bool> ExecuteAsync(ResultEntry entry, CancellationToken cancellationToken)
    {
        var connection = entry.Connection;
        try
        {
            var result = await client.ExecuteAsync(connection.ConnectionId, entry.Sql, PageSize, confirmed: false, cancellationToken);
            if (result.IsFailure && result.Error.Code == DataCodes.ConfirmWrite)
            {
                if (!await dialogs.ConfirmWriteAsync(connection.Profile.Name, entry.Sql))
                {
                    entry.Fail("Não executada: a escrita não foi confirmada.");
                    return false;
                }

                result = await client.ExecuteAsync(connection.ConnectionId, entry.Sql, PageSize, confirmed: true, cancellationToken);
            }

            if (result.IsFailure)
            {
                entry.Fail(result.Error.Message);
                await RefreshTransactionAsync(connection, CancellationToken.None);
                return false;
            }

            entry.Apply(result.Value);
            SetPending(connection, result.Value.HasPendingTransaction);
            return true;
        }
        catch (OperationCanceledException)
        {
            entry.Cancelled();
            await RefreshTransactionAsync(connection, CancellationToken.None);
            return false;
        }
    }

    private async Task RefreshTransactionAsync(OpenConnection connection, CancellationToken cancellationToken)
    {
        var status = await client.TransactionStatusAsync(connection.ConnectionId, cancellationToken);
        if (status.IsSuccess)
            SetPending(connection, status.Value);
    }

    private async Task<bool> EndAsync(OpenConnection? connection, bool commit, CancellationToken cancellationToken)
    {
        if (connection is null)
            return false;

        var ended = commit
            ? await client.CommitAsync(connection.ConnectionId, cancellationToken)
            : await client.RollbackAsync(connection.ConnectionId, cancellationToken);
        if (ended.IsFailure)
        {
            var entry = new ResultEntry(connection, commit ? "COMMIT" : "ROLLBACK");
            entry.Fail(ended.Error.Message);
            Entries.Add(entry);
            Selected = entry;
            OnPropertyChanged(nameof(IsEmpty));
            return false;
        }

        SetPending(connection, false);
        return true;
    }

    private void SetPending(OpenConnection connection, bool pending)
    {
        var changed = pending ? _pending.TryAdd(connection.ConnectionId, connection) : _pending.Remove(connection.ConnectionId);
        if (changed)
            TransactionsChanged();
    }

    private void TransactionsChanged()
    {
        OnPropertyChanged(nameof(HasPendingTransaction));
        OnPropertyChanged(nameof(TransactionText));
    }
}