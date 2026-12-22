using System.Data.Common;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.Data.Engines;

/// <summary>
/// Tudo o que muda de um banco para outro: conexão, dialeto, catálogo, plano e mensagens do servidor (ADR-0021).
/// O resto (sessões, páginas, política de acesso) é comum e fica em <see cref="Sessions.DataConnection"/>.
/// </summary>
internal interface IDatabaseEngine
{
    DatabaseKind Kind { get; }

    EngineCapabilities Capabilities { get; }

    SqlDialect Dialect { get; }

    DbConnection CreateConnection(ConnectionProfile profile, string? password);

    /// <summary>Prepara uma sessão recém-aberta: schema padrão e, se <paramref name="messages"/> vier, as mensagens do servidor.</summary>
    Task PrepareAsync(DbConnection connection, ConnectionProfile profile, List<string>? messages, CancellationToken cancellationToken);

    Task<ServerInfo> ServerInfoAsync(DbConnection connection, CancellationToken cancellationToken);

    Task<string> CurrentSchemaAsync(DbConnection connection, CancellationToken cancellationToken);

    /// <summary>Mensagens do servidor geradas desde a última leitura (<c>DBMS_OUTPUT</c>, <c>RAISE NOTICE</c>).</summary>
    Task ReadMessagesAsync(DbConnection connection, List<string> messages, CancellationToken cancellationToken);

    ICatalogReader Catalog { get; }

    /// <summary>Plano da instrução, sem executá-la. Roda numa transação que é desfeita no fim.</summary>
    Task<Result<ExecutionPlan>> ExplainAsync(DbConnection connection, string sql, CancellationToken cancellationToken);

    /// <summary>Configura o comando antes de rodar: tamanho de busca, LOB, bind por nome.</summary>
    void Configure(DbCommand command);

    /// <summary>Texto de um valor da linha atual, cortado em <paramref name="maxChars"/>.</summary>
    CellValue Read(DbDataReader reader, int ordinal, ResultColumn column, int maxChars);

    /// <summary>O erro do driver numa mensagem para a pessoa, com o código do banco (<c>ORA-00942</c>, <c>42P01</c>).</summary>
    Error Translate(DbException exception, string code);

    /// <summary>Usuário ou senha recusados: a IDE pede a senha de novo.</summary>
    bool IsAuthenticationFailure(DbException exception);

    /// <summary>Um erro dentro de uma transação a invalida inteira (PostgreSQL): cada instrução roda num savepoint.</summary>
    bool NeedsStatementSavepoint { get; }

    /// <summary>Instruções que confirmam a transação sozinhas (DDL no Oracle).</summary>
    bool CommitsImplicitly(string statement);
}

/// <param name="Text">Nulo é <c>NULL</c>.</param>
/// <param name="Full">O valor inteiro, até o teto, quando <see cref="Text"/> veio cortado.</param>
internal readonly record struct CellValue(string? Text, bool Truncated, long? FullLength, string? Full);

/// <summary>Consultas de catálogo de um banco. Cada método roda na sessão de catálogo.</summary>
internal interface ICatalogReader
{
    Task<IReadOnlyList<string>> SchemasAsync(DbConnection connection, CancellationToken cancellationToken);

    Task<IReadOnlyList<SchemaObject>> ObjectsAsync(DbConnection connection, string schema, ObjectKind? kind, CancellationToken cancellationToken);

    Task<Result<TableDetails>> TableAsync(DbConnection connection, string schema, string name, CancellationToken cancellationToken);

    Task<Result<string>> DdlAsync(DbConnection connection, SchemaObject target, CancellationToken cancellationToken);

    Task<Result<IReadOnlyList<ObjectDependency>>> DependenciesAsync(DbConnection connection, SchemaObject target, CancellationToken cancellationToken);

    Task<IReadOnlyList<SchemaObject>> SearchAsync(DbConnection connection, string text, string? schema, int limit, CancellationToken cancellationToken);
}