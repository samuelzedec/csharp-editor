namespace Csharp.Editor.Core.Data;

/// <summary>Tipos de objeto que o explorer mostra; cada banco diz quais tem (<see cref="EngineCapabilities"/>).</summary>
public enum ObjectKind
{
    Table,
    View,
    MaterializedView,
    Sequence,
    Package,
    Procedure,
    Function,
    Trigger,
    Synonym,
    Type,
}

/// <summary>O que um banco oferece, para a UI e as ferramentas não perguntarem o que ele não tem.</summary>
/// <param name="HasServerOutput">Mensagens do servidor no console (<c>DBMS_OUTPUT</c>).</param>
/// <param name="HasDependencies">Sabe dizer o que um objeto usa e quem o usa.</param>
public sealed record EngineCapabilities(DatabaseKind Kind, IReadOnlyList<ObjectKind> ObjectKinds, bool HasServerOutput, bool HasDependencies);

/// <param name="IsValid">Falso para objeto inválido (PL/SQL que não compila).</param>
public sealed record SchemaObject(string Schema, string Name, ObjectKind Kind, bool IsValid = true);

public sealed record TableColumn(int Position, string Name, string DataType, bool IsNullable, string? Default, string? Comment, bool IsPrimaryKey);

public sealed record TableIndex(string Name, IReadOnlyList<string> Columns, bool IsUnique);

/// <summary>Chave estrangeira de <see cref="Schema"/>.<see cref="Table"/> para a tabela referenciada.</summary>
/// <param name="OnDelete">O que acontece ao excluir a linha referenciada (<c>CASCADE</c>, <c>SET NULL</c>).</param>
public sealed record ForeignKey(
    string Name,
    string Schema,
    string Table,
    IReadOnlyList<string> Columns,
    string ReferencedSchema,
    string ReferencedTable,
    IReadOnlyList<string> ReferencedColumns,
    string? OnDelete);

/// <summary>Estrutura de uma tabela ou view.</summary>
/// <param name="EstimatedRows">Linhas pela estatística do banco; nulo se nunca foi coletada.</param>
/// <param name="Outgoing">Chaves desta tabela para outras.</param>
/// <param name="Incoming">Chaves de outras tabelas que apontam para esta.</param>
public sealed record TableDetails(
    SchemaObject Table,
    string? Comment,
    long? EstimatedRows,
    IReadOnlyList<TableColumn> Columns,
    IReadOnlyList<TableIndex> Indexes,
    IReadOnlyList<ForeignKey> Outgoing,
    IReadOnlyList<ForeignKey> Incoming);

/// <param name="UsedByObject">Verdadeiro: o objeto consultado usa este. Falso: este usa o objeto consultado.</param>
public sealed record ObjectDependency(string Schema, string Name, string Type, bool UsedByObject);

/// <summary>Versão do servidor, para mostrar ao testar a conexão.</summary>
public sealed record ServerInfo(string Version, string Banner);