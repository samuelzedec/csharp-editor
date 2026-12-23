using System.Collections.ObjectModel;
using System.Globalization;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.App.Features.Database;

internal enum TableSection
{
    Data,
    Columns,
    Indexes,
    Relations,
    Ddl,
}

/// <summary>Comandos do registro (ADR-0009) que a barra da aba usa; os mesmos para todas as abas de tabela.</summary>
internal sealed record TableCommands(
    System.Windows.Input.ICommand Count,
    System.Windows.Input.ICommand Next,
    System.Windows.Input.ICommand Previous,
    System.Windows.Input.ICommand Reload,
    System.Windows.Input.ICommand AddFilter,
    System.Windows.Input.ICommand ClearFilters,
    System.Windows.Input.ICommand ApplyFilter,
    System.Windows.Input.ICommand CancelFilter);

internal enum PlaceholderKind
{
    Loading,
    Empty,
    Failed,
}

/// <summary>O que aparece no lugar do conteúdo de uma seção: carregando, vazio ou erro.</summary>
internal sealed record TablePlaceholder(PlaceholderKind Kind, string Title, string? Detail = null, bool CanClearFilters = false)
{
    public bool IsLoading => Kind == PlaceholderKind.Loading;

    public bool IsFailed => Kind == PlaceholderKind.Failed;
}

/// <summary>Filtro aplicado, como etiqueta removível acima da grade.</summary>
internal sealed record FilterChip(ColumnFilter Filter, string Text);

/// <summary>
/// Aba de um objeto do banco (ADR-0022). Tabelas e views têm a grade paginada, com filtros, ordenação,
/// contagem, chave estrangeira como link e painel de valor, mais Colunas, Índices, Relações e DDL. Os
/// outros objetos (packages, funções, triggers) mostram só o código, para leitura.
/// </summary>
internal sealed partial class TableTabViewModel : ContentTab
{
    public const int PageSize = 500;

    private readonly IDataClient _client;
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _pageLoad;
    private CancellationTokenSource? _valueLoad;
    private ResultPage? _page;
    private IReadOnlyList<ResultColumn> _columns = [];
    private bool _ddlLoaded;
    private bool _ddlLoading;
    private bool _opening;
    private string? _ddlError;
    private string? _detailsError;

    public TableTabViewModel(IDataClient client, OpenConnection connection, SchemaObject target, IReadOnlyList<ColumnFilter>? filters = null)
    {
        _client = client;
        Connection = connection;
        Target = target;
        HasData = target.Kind is ObjectKind.Table or ObjectKind.View or ObjectKind.MaterializedView or ObjectKind.Synonym;
        Title = target.Name;
        ToolTip = $"{target.Schema}.{target.Name} em {connection.Profile.Name}";
        foreach (var filter in filters ?? [])
            Filters.Add(new FilterChip(filter, Describe(filter)));

        Key = $"{connection.Profile.Id}|{target.Schema}.{target.Name}|{string.Join(';', Filters.Select(chip => chip.Text))}";
        Sections = HasData
            ?
            [
                new(TableSection.Data, "Dados"),
                new(TableSection.Columns, "Colunas"),
                new(TableSection.Indexes, "Índices"),
                new(TableSection.Relations, "Relações"),
                new(TableSection.Ddl, "DDL"),
            ]
            : [new(TableSection.Ddl, "Código")];
        Section = Sections[0];
    }

    public OpenConnection Connection { get; }

    public SchemaObject Target { get; }

    /// <summary>Identifica a aba: o mesmo objeto com os mesmos filtros reaproveita a aba aberta.</summary>
    public string Key { get; }

    public bool HasData { get; }

    public override string IconData => DatabaseIcons.For(Target.Kind);

    public TableCommands? Commands { get; set; }

    /// <summary>Segue uma chave estrangeira: abre a tabela referenciada já filtrada. Ligado pelo painel.</summary>
    public Func<SchemaObject, IReadOnlyList<ColumnFilter>?, Task>? Follow { get; set; }

    public IReadOnlyList<Option<TableSection>> Sections { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDataSection), nameof(IsDdlSection), nameof(IsDetailSection), nameof(DetailGrid), nameof(IsRelationsSection))]
    [NotifyPropertyChangedFor(nameof(Placeholder), nameof(ShowsDdl), nameof(ShowsError), nameof(IsRefreshing))]
    public partial Option<TableSection> Section { get; set; }

    public bool IsDataSection => Section.Value == TableSection.Data;

    public bool IsDdlSection => Section.Value == TableSection.Ddl;

    public bool IsDetailSection => Section.Value is TableSection.Columns or TableSection.Indexes or TableSection.Relations;

    public bool IsRelationsSection => Section.Value == TableSection.Relations;

    partial void OnSectionChanged(Option<TableSection> value)
    {
        if (value.Value == TableSection.Ddl && !_ddlLoaded)
            _ = LoadDdlAsync(_lifetime.Token);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Placeholder), nameof(ShowsError), nameof(IsRefreshing))]
    public partial GridData Grid { get; private set; } = GridData.Empty;

    /// <summary>Grade da seção Colunas, Índices ou Relações, conforme a seção escolhida.</summary>
    public GridData DetailGrid => Section.Value switch
    {
        TableSection.Columns => ColumnsGrid,
        TableSection.Indexes => IndexesGrid,
        TableSection.Relations => RelationsGrid,
        _ => GridData.Empty,
    };

    public GridData ColumnsGrid { get; private set; } = GridData.Empty;

    public GridData IndexesGrid { get; private set; } = GridData.Empty;

    public GridData RelationsGrid { get; private set; } = GridData.Empty;

    public TableDetails? Details { get; private set; }

    [ObservableProperty]
    public partial string? Ddl { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Placeholder), nameof(ShowsError))]
    public partial string? Error { get; private set; }

    /// <summary>Erro em faixa, acima do que já está na tela; sem nada na tela, o erro vai no <see cref="Placeholder"/>.</summary>
    public bool ShowsError => Error is not null && Placeholder is not { IsFailed: true };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Placeholder), nameof(ShowsError), nameof(IsRefreshing))]
    public partial bool IsLoading { get; private set; }

    /// <summary>Buscando outra página com a atual ainda na tela.</summary>
    public bool IsRefreshing => IsLoading && IsDataSection && Grid.Columns.Count > 0;

    public bool ShowsDdl => IsDdlSection && Placeholder is null;

    /// <summary>Estado da seção à vista quando não há conteúdo para mostrar; nulo com conteúdo.</summary>
    public TablePlaceholder? Placeholder => Section.Value switch
    {
        TableSection.Data => DataPlaceholder(),
        TableSection.Ddl when _ddlLoading => new(PlaceholderKind.Loading, $"Buscando o código de {Target.Name}…"),
        TableSection.Ddl when _ddlError is not null => new(PlaceholderKind.Failed, $"Não foi possível ler o código de {Target.Name}", _ddlError),
        TableSection.Ddl => null,
        _ when Details is null && _opening => new(PlaceholderKind.Loading, $"Lendo a estrutura de {Target.Name}…"),
        _ when Details is null && _detailsError is not null => new(PlaceholderKind.Failed, $"Não foi possível ler a estrutura de {Target.Name}", _detailsError),
        _ when Details is null || DetailGrid.Rows.Count > 0 => null,
        TableSection.Indexes => new(PlaceholderKind.Empty, "Nenhum índice"),
        TableSection.Relations => new(PlaceholderKind.Empty, "Nenhuma relação", "Nenhuma chave estrangeira sai desta tabela nem chega nela."),
        _ => new(PlaceholderKind.Empty, "Nenhuma coluna"),
    };

    private TablePlaceholder? DataPlaceholder()
    {
        if (Grid.Columns.Count == 0)
        {
            if (IsLoading)
                return new(PlaceholderKind.Loading, _opening && Details is null && _detailsError is null ? $"Lendo a estrutura de {Target.Name}…" : $"Buscando as linhas de {Target.Name}…");

            return Error is null ? null : new(PlaceholderKind.Failed, $"Não foi possível abrir {Target.Name}", Error);
        }

        if (Grid.Rows.Count > 0 || IsLoading || Error is not null)
            return null;

        return HasFilters
            ? new(PlaceholderKind.Empty, "Nenhuma linha com esses filtros", CanClearFilters: true)
            : new(PlaceholderKind.Empty, "Nenhuma linha", $"{Target.Name} está vazia.");
    }

    private void RefreshPlaceholder()
    {
        OnPropertyChanged(nameof(Placeholder));
        OnPropertyChanged(nameof(ShowsDdl));
        OnPropertyChanged(nameof(ShowsError));
    }

    [ObservableProperty]
    public partial int Offset { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanNext))]
    public partial bool HasMore { get; private set; }

    public bool CanPrevious => Offset > 0;

    public bool CanNext => HasMore;

    [ObservableProperty]
    public partial string PageText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? RowCountText { get; private set; }

    public ColumnSort? Sort { get; private set; }

    public ObservableCollection<FilterChip> Filters { get; } = [];

    public bool HasFilters => Filters.Count > 0;

    // ---- painel de valor ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValue))]
    public partial string? ValueTitle { get; private set; }

    [ObservableProperty]
    public partial string? ValueText { get; private set; }

    [ObservableProperty]
    public partial bool IsValueLoading { get; private set; }

    public bool HasValue => ValueTitle is not null;

    // ---- editor de filtro ----

    [ObservableProperty]
    public partial bool IsEditingFilter { get; set; }

    public IReadOnlyList<ResultColumn> FilterColumns => _columns;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FilterOperators), nameof(CanIgnoreCase))]
    public partial ResultColumn? FilterColumn { get; set; }

    public IReadOnlyList<Option<FilterOperator>> FilterOperators => OperatorsFor(FilterColumn?.Type ?? ColumnType.Other);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsValue), nameof(NeedsSecondValue), nameof(ValueHint))]
    public partial Option<FilterOperator>? FilterOperator { get; set; }

    [ObservableProperty]
    public partial string FilterValue { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FilterSecondValue { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool FilterIgnoreCase { get; set; } = true;

    public bool NeedsValue => FilterOperator?.Value is not (Core.Data.FilterOperator.IsNull or Core.Data.FilterOperator.IsNotNull) && FilterOperator is not null;

    public bool NeedsSecondValue => FilterOperator?.Value == Core.Data.FilterOperator.Between;

    public bool CanIgnoreCase => FilterColumn?.Type is ColumnType.Text or ColumnType.Large;

    public string ValueHint => FilterOperator?.Value switch
    {
        Core.Data.FilterOperator.In => "valores separados por ;",
        Core.Data.FilterOperator.Like => "% e _ como curingas",
        _ when FilterColumn?.Type == ColumnType.Date => "16/10/2026 ou 2026-10-16 14:30",
        _ => "valor",
    };

    partial void OnFilterColumnChanged(ResultColumn? value) => FilterOperator = FilterOperators.FirstOrDefault();

    // ---- carga ----

    /// <summary>
    /// Primeira carga: estrutura e primeira página (ou o código, nos objetos sem dados). A aba fechada no meio da carga
    /// cancela o pedido; aí não há o que mostrar, e o cancelamento termina aqui.
    /// </summary>
    public async Task LoadAsync()
    {
        var cancellationToken = _lifetime.Token;
        try
        {
            if (!HasData)
            {
                await LoadDdlAsync(cancellationToken);
                return;
            }

            _opening = true;
            _detailsError = null;
            Error = null;
            IsLoading = true;
            RefreshPlaceholder();
            var details = await _client.TableAsync(Connection.ConnectionId, Target.Schema, Target.Name, cancellationToken);
            if (details.IsSuccess)
                ApplyDetails(details.Value!);
            else
                _detailsError = details.Error.Message;

            RefreshPlaceholder();
            await LoadPageAsync(0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            IsLoading = false;
        }
        finally
        {
            _opening = false;
            RefreshPlaceholder();
        }
    }

    private void ApplyDetails(TableDetails details)
    {
        Details = details;
        ColumnsGrid = new GridData(
            [new("Coluna", null, ColumnType.Text), new("Tipo", null, ColumnType.Text), new("Nulo", null, ColumnType.Text), new("Padrão", null, ColumnType.Text), new("PK", null, ColumnType.Text), new("Comentário", null, ColumnType.Text)],
            [.. details.Columns.OrderBy(column => column.Position).Select(column => new string?[] { column.Name, column.DataType, column.IsNullable ? "sim" : "não", column.Default, column.IsPrimaryKey ? "sim" : null, column.Comment })]);
        IndexesGrid = new GridData(
            [new("Índice", null, ColumnType.Text), new("Colunas", null, ColumnType.Text), new("Único", null, ColumnType.Text)],
            [.. details.Indexes.Select(index => new string?[] { index.Name, string.Join(", ", index.Columns), index.IsUnique ? "sim" : "não" })]);
        RelationsGrid = new GridData(
            [new("Direção", null, ColumnType.Text), new("Chave", null, ColumnType.Text), new("Colunas", null, ColumnType.Text), new("Tabela", null, ColumnType.Text, IsLink: true), new("Colunas da tabela", null, ColumnType.Text), new("Ao apagar", null, ColumnType.Text)],
            [
                .. details.Outgoing.Select(key => new string?[] { "referencia", key.Name, string.Join(", ", key.Columns), $"{key.ReferencedSchema}.{key.ReferencedTable}", string.Join(", ", key.ReferencedColumns), key.OnDelete }),
                .. details.Incoming.Select(key => new string?[] { "referenciada por", key.Name, string.Join(", ", key.ReferencedColumns), $"{key.Schema}.{key.Table}", string.Join(", ", key.Columns), key.OnDelete }),
            ]);
        if (details.EstimatedRows is { } estimate && RowCountText is null)
            RowCountText = $"≈ {Number(estimate)} linhas";

        OnPropertyChanged(nameof(DetailGrid));
    }

    /// <summary>Os filtros mudaram: a contagem anterior não vale mais (sem filtro, volta a estimativa).</summary>
    private void ResetCount() =>
        RowCountText = Filters.Count == 0 && Details?.EstimatedRows is { } estimate ? $"≈ {Number(estimate)} linhas" : null;

    private TableQuery Query => new(Target.Schema, Target.Name, [.. Filters.Select(chip => chip.Filter)], Sort is null ? [] : [Sort]);

    public async Task LoadPageAsync(int offset)
    {
        _pageLoad?.Cancel();
        var load = _pageLoad = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        IsLoading = true;
        Error = null;
        try
        {
            var result = await _client.TablePageAsync(Connection.ConnectionId, Query, offset, PageSize, load.Token);
            if (load.IsCancellationRequested)
                return;

            if (result.IsFailure)
            {
                Error = result.Error.Message;
                return;
            }

            ApplyPage(offset, result.Value!);
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
        }
        finally
        {
            if (_pageLoad == load)
                IsLoading = false;
        }
    }

    private void ApplyPage(int offset, TablePage page)
    {
        _page = page.Page;
        _columns = page.Columns;
        OnPropertyChanged(nameof(FilterColumns));
        Offset = offset;
        OnPropertyChanged(nameof(CanPrevious));
        HasMore = page.Page.HasMore;
        var links = Details?.Outgoing.SelectMany(key => key.Columns).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var sortIndex = Sort is null ? -1 : IndexOf(Sort.Column);
        Grid = new GridData([.. page.Columns.Select(column => new GridColumn(column.Name, column.DataType, column.Type, links.Contains(column.Name)))], page.Page.Rows)
        {
            FirstRowNumber = offset + 1,
            Truncated = page.Page.Truncated.Select(cell => (cell.Row, cell.Column)).ToHashSet(),
            SortColumn = sortIndex < 0 ? null : sortIndex,
            SortDescending = Sort?.Descending ?? false,
        };
        var count = page.Page.Rows.Count;
        PageText = count == 0
            ? "Nenhuma linha"
            : $"Linhas {Number(offset + 1)} a {Number(offset + count)}{(page.Page.HitSizeLimit ? " (página cortada pelo tamanho)" : string.Empty)}";
        ValueTitle = null;
        ValueText = null;
        SelectedCell = null;
    }

    private int IndexOf(string column)
    {
        for (var index = 0; index < _columns.Count; index++)
        {
            if (string.Equals(_columns[index].Name, column, StringComparison.Ordinal))
                return index;
        }

        return -1;
    }

    public Task NextPageAsync() => HasMore && _page is { } page ? LoadPageAsync(Offset + page.Rows.Count) : Task.CompletedTask;

    public Task PreviousPageAsync() => Offset > 0 ? LoadPageAsync(Math.Max(0, Offset - PageSize)) : Task.CompletedTask;

    /// <summary>Busca de novo o que está à vista; também é o "Tentar de novo" de uma carga que falhou.</summary>
    public Task ReloadAsync()
    {
        if (_opening)
            return Task.CompletedTask;

        if (!HasData || (IsDdlSection && _ddlError is not null))
            return LoadDdlAsync(_lifetime.Token);

        return Details is null ? LoadAsync() : LoadPageAsync(Offset);
    }

    public async Task CountAsync()
    {
        RowCountText = "contando…";
        var result = await _client.TableCountAsync(Connection.ConnectionId, Query, _lifetime.Token);
        RowCountText = result.IsSuccess ? $"{Number(result.Value)} linhas" : null;
        if (result.IsFailure)
            Error = result.Error.Message;
    }

    /// <summary>Clique no cabeçalho: crescente, decrescente e sem ordem, nessa volta.</summary>
    public Task SortAsync(int column)
    {
        if (column < 0 || column >= _columns.Count)
            return Task.CompletedTask;

        var name = _columns[column].Name;
        Sort = Sort?.Column != name ? new ColumnSort(name, false) : Sort.Descending ? null : new ColumnSort(name, true);
        return LoadPageAsync(0);
    }

    private async Task LoadDdlAsync(CancellationToken cancellationToken)
    {
        _ddlLoaded = true;
        _ddlLoading = true;
        _ddlError = null;
        RefreshPlaceholder();
        try
        {
            var result = await _client.DdlAsync(Connection.ConnectionId, Target, cancellationToken);
            Ddl = result.IsSuccess ? result.Value : null;
            _ddlError = result.IsFailure ? result.Error.Message : null;
            _ddlLoaded = result.IsSuccess;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            _ddlLoading = false;
            RefreshPlaceholder();
        }
    }

    // ---- filtros ----

    public void StartFilter(int? column = null)
    {
        FilterColumn = column is { } index && index >= 0 && index < _columns.Count ? _columns[index] : FilterColumn ?? _columns.FirstOrDefault();
        FilterValue = string.Empty;
        FilterSecondValue = string.Empty;
        IsEditingFilter = true;
        FilterRequested?.Invoke();
    }

    public void CancelFilter() => IsEditingFilter = false;

    /// <summary>O editor de filtro abriu: a view põe o foco no valor.</summary>
    public event Action? FilterRequested;

    public void CloseValue()
    {
        _valueLoad?.Cancel();
        ValueTitle = null;
        ValueText = null;
        IsValueLoading = false;
    }

    /// <summary>Aplica o filtro do editor e volta para a primeira página.</summary>
    public async Task<bool> ApplyFilterAsync()
    {
        if (FilterColumn is not { } column || FilterOperator is not { } option)
            return false;

        IReadOnlyList<string> values = option.Value switch
        {
            Core.Data.FilterOperator.IsNull or Core.Data.FilterOperator.IsNotNull => [],
            Core.Data.FilterOperator.Between => [FilterValue.Trim(), FilterSecondValue.Trim()],
            Core.Data.FilterOperator.In => [.. FilterValue.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            _ => [FilterValue.Trim()],
        };
        if (NeedsValue && (values.Count == 0 || values.Any(value => value.Length == 0)))
        {
            Error = "Preencha o valor do filtro.";
            return false;
        }

        var filter = new ColumnFilter(column.Name, option.Value, values, CanIgnoreCase && FilterIgnoreCase);
        Filters.Add(new FilterChip(filter, Describe(filter)));
        OnPropertyChanged(nameof(HasFilters));
        ResetCount();
        IsEditingFilter = false;
        await LoadPageAsync(0);
        return true;
    }

    public Task RemoveFilterAsync(FilterChip chip)
    {
        if (!Filters.Remove(chip))
            return Task.CompletedTask;

        OnPropertyChanged(nameof(HasFilters));
        ResetCount();
        return LoadPageAsync(0);
    }

    public Task ClearFiltersAsync()
    {
        if (Filters.Count == 0)
            return Task.CompletedTask;

        Filters.Clear();
        OnPropertyChanged(nameof(HasFilters));
        ResetCount();
        return LoadPageAsync(0);
    }

    internal static IReadOnlyList<Option<FilterOperator>> OperatorsFor(ColumnType type)
    {
        Option<FilterOperator> O(FilterOperator value) => new(value, OperatorTitle(value, type));
        return type switch
        {
            ColumnType.Text => [O(Core.Data.FilterOperator.Contains), O(Core.Data.FilterOperator.Equals), O(Core.Data.FilterOperator.NotEquals), O(Core.Data.FilterOperator.StartsWith), O(Core.Data.FilterOperator.EndsWith), O(Core.Data.FilterOperator.Like), O(Core.Data.FilterOperator.In), O(Core.Data.FilterOperator.IsNull), O(Core.Data.FilterOperator.IsNotNull)],
            ColumnType.Number => [O(Core.Data.FilterOperator.Equals), O(Core.Data.FilterOperator.NotEquals), O(Core.Data.FilterOperator.Greater), O(Core.Data.FilterOperator.GreaterOrEqual), O(Core.Data.FilterOperator.Less), O(Core.Data.FilterOperator.LessOrEqual), O(Core.Data.FilterOperator.Between), O(Core.Data.FilterOperator.In), O(Core.Data.FilterOperator.IsNull), O(Core.Data.FilterOperator.IsNotNull)],
            ColumnType.Date => [O(Core.Data.FilterOperator.Equals), O(Core.Data.FilterOperator.GreaterOrEqual), O(Core.Data.FilterOperator.LessOrEqual), O(Core.Data.FilterOperator.Between), O(Core.Data.FilterOperator.IsNull), O(Core.Data.FilterOperator.IsNotNull)],
            ColumnType.Boolean => [O(Core.Data.FilterOperator.Equals), O(Core.Data.FilterOperator.IsNull), O(Core.Data.FilterOperator.IsNotNull)],
            ColumnType.Large => [O(Core.Data.FilterOperator.Contains), O(Core.Data.FilterOperator.IsNull), O(Core.Data.FilterOperator.IsNotNull)],
            ColumnType.Binary => [O(Core.Data.FilterOperator.IsNull), O(Core.Data.FilterOperator.IsNotNull)],
            _ => [O(Core.Data.FilterOperator.Equals), O(Core.Data.FilterOperator.NotEquals), O(Core.Data.FilterOperator.IsNull), O(Core.Data.FilterOperator.IsNotNull)],
        };
    }

    private static string OperatorTitle(FilterOperator value, ColumnType type) => value switch
    {
        Core.Data.FilterOperator.Equals => "igual a",
        Core.Data.FilterOperator.NotEquals => "diferente de",
        Core.Data.FilterOperator.Less => "menor que",
        Core.Data.FilterOperator.LessOrEqual => type == ColumnType.Date ? "até" : "menor ou igual a",
        Core.Data.FilterOperator.Greater => "maior que",
        Core.Data.FilterOperator.GreaterOrEqual => type == ColumnType.Date ? "a partir de" : "maior ou igual a",
        Core.Data.FilterOperator.Contains => "contém",
        Core.Data.FilterOperator.StartsWith => "começa com",
        Core.Data.FilterOperator.EndsWith => "termina com",
        Core.Data.FilterOperator.Like => "LIKE",
        Core.Data.FilterOperator.In => "um destes",
        Core.Data.FilterOperator.Between => "entre",
        Core.Data.FilterOperator.IsNull => "é nulo",
        Core.Data.FilterOperator.IsNotNull => "não é nulo",
        _ => value.ToString(),
    };

    internal static string Describe(ColumnFilter filter)
    {
        var title = OperatorTitle(filter.Operator, ColumnType.Other);
        return filter.Operator switch
        {
            Core.Data.FilterOperator.IsNull or Core.Data.FilterOperator.IsNotNull => $"{filter.Column} {title}",
            Core.Data.FilterOperator.Between when filter.Values is [var low, var high] => $"{filter.Column} entre {low} e {high}",
            Core.Data.FilterOperator.In => $"{filter.Column} em ({string.Join("; ", filter.Values)})",
            _ => $"{filter.Column} {title} {string.Join(", ", filter.Values)}",
        };
    }

    // ---- célula selecionada ----

    /// <summary>Mostra o valor da célula no painel; se veio cortado, busca o valor inteiro no servidor.</summary>
    public async Task SelectCellAsync(int row, int column)
    {
        if (_page is not { } page || row < 0 || row >= page.Rows.Count || column < 0 || column >= _columns.Count)
            return;

        _valueLoad?.Cancel();
        SelectedCell = (row, column);
        var value = page.Rows[row].Length > column ? page.Rows[row][column] : null;
        ValueTitle = $"{_columns[column].Name}  {_columns[column].DataType}";
        ValueText = value ?? "NULL";
        IsValueLoading = false;
        if (!page.Truncated.Any(cell => cell.Row == row && cell.Column == column) || page.ValuesId is not { } valuesId)
            return;

        var load = _valueLoad = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        IsValueLoading = true;
        try
        {
            var full = await _client.ReadValueAsync(Connection.ConnectionId, valuesId, row, column, load.Token);
            if (load.IsCancellationRequested)
                return;

            ValueText = full.IsSuccess ? full.Value : $"{value}…\n\n({full.Error.Message})";
        }
        catch (OperationCanceledException) when (load.IsCancellationRequested)
        {
        }
        finally
        {
            if (_valueLoad == load)
                IsValueLoading = false;
        }
    }

    /// <summary>Última célula escolhida na grade de dados (linha da página, coluna).</summary>
    [ObservableProperty]
    public partial (int Row, int Column)? SelectedCell { get; private set; }

    /// <summary>Texto da célula como está na página (para copiar).</summary>
    public string? CellText(int row, int column) =>
        _page is { } page && row >= 0 && row < page.Rows.Count && column >= 0 && column < page.Rows[row].Length ? page.Rows[row][column] : null;

    /// <summary>
    /// Segue a chave estrangeira da coluna: abre a tabela referenciada filtrada pelos valores da linha. Falso
    /// quando a coluna não é chave estrangeira ou o valor é nulo.
    /// </summary>
    public async Task<bool> FollowAsync(int row, int column)
    {
        if (Follow is null || Details is null || _page is not { } page || row < 0 || row >= page.Rows.Count || column < 0 || column >= _columns.Count)
            return false;

        var name = _columns[column].Name;
        if (Details.Outgoing.FirstOrDefault(key => key.Columns.Contains(name, StringComparer.OrdinalIgnoreCase)) is not { } foreignKey)
            return false;

        var filters = new List<ColumnFilter>();
        for (var index = 0; index < foreignKey.Columns.Count && index < foreignKey.ReferencedColumns.Count; index++)
        {
            var source = IndexOf(foreignKey.Columns[index]);
            if (source < 0 || page.Rows[row].ElementAtOrDefault(source) is not { } value)
                return false;

            filters.Add(new ColumnFilter(foreignKey.ReferencedColumns[index], Core.Data.FilterOperator.Equals, [value]));
        }

        await Follow(new SchemaObject(foreignKey.ReferencedSchema, foreignKey.ReferencedTable, ObjectKind.Table), filters);
        return true;
    }

    /// <summary>Na grade de Relações: abre a outra tabela da relação.</summary>
    public async Task<bool> OpenRelationAsync(int row)
    {
        if (Follow is null || Details is null || row < 0)
            return false;

        var outgoing = Details.Outgoing.Count;
        SchemaObject? other = row < outgoing
            ? new SchemaObject(Details.Outgoing[row].ReferencedSchema, Details.Outgoing[row].ReferencedTable, ObjectKind.Table)
            : row - outgoing < Details.Incoming.Count
                ? new SchemaObject(Details.Incoming[row - outgoing].Schema, Details.Incoming[row - outgoing].Table, ObjectKind.Table)
                : null;
        if (other is null)
            return false;

        await Follow(other, null);
        return true;
    }

    public override void Closed() => _lifetime.Cancel();

    internal static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '.');
}