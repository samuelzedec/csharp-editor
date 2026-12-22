namespace Csharp.Editor.Core.Data;

/// <summary>Família do tipo de uma coluna, para alinhar, filtrar e formatar.</summary>
public enum ColumnType
{
    Text,
    Number,
    Date,
    Boolean,
    Binary,

    /// <summary>LOB, XML e afins: o valor vem cortado.</summary>
    Large,
    Other,
}

public sealed record ResultColumn(string Name, string DataType, ColumnType Type);

/// <summary>Valor que veio cortado; <see cref="FullLength"/> é nulo quando o banco não diz o tamanho.</summary>
public sealed record CellTruncation(int Row, int Column, long? FullLength);

/// <summary>
/// Uma página de linhas, já formatadas como texto (nulo é <c>NULL</c>). Valores grandes vêm só no começo.
/// </summary>
/// <param name="HasMore">Há mais linhas depois desta página.</param>
/// <param name="HitSizeLimit">A página veio com menos linhas porque passou do teto de tamanho.</param>
public sealed record ResultPage(IReadOnlyList<string?[]> Rows, IReadOnlyList<CellTruncation> Truncated, bool HasMore, bool HitSizeLimit)
{
    /// <summary>Identifica a página no pedido do valor inteiro de uma célula cortada; nulo quando nada foi cortado.</summary>
    public string? ValuesId { get; init; }
}

/// <summary>Resultado de uma instrução do console.</summary>
/// <param name="ResultId">Cursor aberto para buscar mais páginas; nulo quando não há mais.</param>
/// <param name="RowsAffected">Linhas afetadas por uma escrita.</param>
/// <param name="Messages">Mensagens do servidor (<c>DBMS_OUTPUT</c>, avisos).</param>
/// <param name="HasPendingTransaction">Há escrita não confirmada na sessão do console depois desta instrução.</param>
public sealed record ExecutionResult(
    string? ResultId,
    IReadOnlyList<ResultColumn> Columns,
    ResultPage? Page,
    long? RowsAffected,
    IReadOnlyList<string> Messages,
    double ElapsedMilliseconds,
    bool HasPendingTransaction);

public enum FilterOperator
{
    Equals,
    NotEquals,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
    Contains,
    StartsWith,
    EndsWith,
    Like,
    In,
    Between,
    IsNull,
    IsNotNull,
}

/// <param name="Values">Um valor para a maioria dos operadores, dois em <see cref="FilterOperator.Between"/>,
/// vários em <see cref="FilterOperator.In"/> e nenhum em nulo e não nulo. Datas aceitam <c>16/10/2026</c> e
/// <c>2026-10-16 14:30</c>; números aceitam vírgula decimal.</param>
public sealed record ColumnFilter(string Column, FilterOperator Operator, IReadOnlyList<string> Values, bool IgnoreCase = false);

public sealed record ColumnSort(string Column, bool Descending);

/// <summary>Linhas de uma tabela com filtros e ordenação, montadas pelo servidor com bind de cada valor.</summary>
public sealed record TableQuery(string Schema, string Table, IReadOnlyList<ColumnFilter> Filters, IReadOnlyList<ColumnSort> Sort);

/// <summary>Um passo do plano de execução, no formato comum aos bancos.</summary>
/// <param name="Target">Objeto lido pelo passo (tabela, índice).</param>
/// <param name="Detail">Condições de acesso e de filtro, como o banco escreve.</param>
public sealed record PlanNode(int Id, string Operation, string? Target, double? Cost, double? Rows, string? Detail, IReadOnlyList<PlanNode> Children);

public sealed record PlanWarning(int NodeId, string Message);

public sealed record ExecutionPlan(PlanNode Root, IReadOnlyList<PlanWarning> Warnings);