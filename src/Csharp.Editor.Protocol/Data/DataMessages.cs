using System.Text.Json.Serialization;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;

namespace Csharp.Editor.Protocol.Data;

/// <summary>Métodos do protocolo entre a IDE e o servidor de dados (ADR-0019).</summary>
public static class DataMethods
{
    public const string Initialize = "initialize";
    public const string TestConnection = "connection/test";
    public const string Unlock = "connection/unlock";
    public const string Forget = "connection/forget";
    public const string Open = "session/open";
    public const string Close = "session/close";
    public const string Schemas = "catalog/schemas";
    public const string Objects = "catalog/objects";
    public const string Table = "catalog/table";
    public const string Ddl = "catalog/ddl";
    public const string Dependencies = "catalog/dependencies";
    public const string Search = "catalog/search";
    public const string TablePage = "table/page";
    public const string TableCount = "table/count";
    public const string Execute = "query/execute";
    public const string Fetch = "query/fetch";
    public const string Commit = "transaction/commit";
    public const string Rollback = "transaction/rollback";
    public const string TransactionStatus = "transaction/status";
    public const string Explain = "plan/explain";
    public const string Inspect = "query/inspect";
    public const string ReadValue = "value/read";
}

/// <summary>Erro de domínio, que atravessa o protocolo com tipo e código.</summary>
public sealed record DataError(ErrorType Type, string Code, string Message)
{
    public static DataError From(Error error) => new(error.Type, error.Code ?? DataCodes.QueryFailed, error.Message);

    public Error ToError() => Type switch
    {
        ErrorType.Validation => Error.Validation(Message, Code),
        ErrorType.NotFound => Error.NotFound(Message, Code),
        ErrorType.Conflict => Error.Conflict(Message, Code),
        ErrorType.Unavailable => Error.Unavailable(Message, Code),
        ErrorType.Protocol => Error.Protocol(Message, Code),
        _ => Error.Failure(Message, Code),
    };
}

/// <summary>Resposta do servidor: o valor ou o erro de domínio. Erro JSON-RPC fica para falha de protocolo.</summary>
public sealed record DataReply<T>(T? Value, DataError? Error)
{
    public static DataReply<T> From(Result<T> result) =>
        result.IsSuccess ? new(result.Value, null) : new(default, DataError.From(result.Error));
}

public sealed record InitializeResult(string Version, IReadOnlyList<EngineCapabilities> Engines);

/// <param name="Password">Nulo usa a senha lembrada ou já informada nesta execução.</param>
public sealed record TestConnectionParams(ConnectionProfile Profile, string? Password);

/// <param name="Remember">Guarda no cofre do sistema; senão, vale até o servidor fechar.</param>
public sealed record UnlockParams(string ProfileId, string Password, bool Remember);

public sealed record ProfileParams(string ProfileId);

public sealed record OpenParams(ConnectionProfile Profile);

/// <param name="ConnectionId">Identifica a conexão aberta nas chamadas seguintes.</param>
public sealed record OpenResult(string ConnectionId, ServerInfo Server, string CurrentSchema, EngineCapabilities Capabilities);

public sealed record ConnectionParams(string ConnectionId);

/// <param name="Kind">Nulo traz todos os tipos que o banco tem.</param>
public sealed record ObjectsParams(string ConnectionId, string Schema, ObjectKind? Kind);

public sealed record ObjectParams(string ConnectionId, string Schema, string Name, ObjectKind Kind);

/// <param name="Schema">Nulo procura em todos os schemas visíveis.</param>
public sealed record SearchParams(string ConnectionId, string Text, string? Schema, int Limit);

public sealed record TablePageParams(string ConnectionId, TableQuery Query, int Offset, int PageSize);

public sealed record TablePage(IReadOnlyList<ResultColumn> Columns, ResultPage Page);

public sealed record TableCountParams(string ConnectionId, TableQuery Query);

/// <param name="Confirmed">A pessoa já confirmou a escrita, numa conexão que pede confirmação.</param>
public sealed record ExecuteParams(string ConnectionId, string Sql, int PageSize, bool Confirmed);

public sealed record FetchParams(string ConnectionId, string ResultId, int PageSize);

public sealed record ExplainParams(string ConnectionId, string Sql);

/// <summary>Consulta do Claude: só leitura, em transação <c>READ ONLY</c> desfeita em seguida, com teto de linhas.</summary>
public sealed record InspectParams(string ConnectionId, string Sql, int MaxRows);

/// <param name="ValuesId">O <see cref="ResultPage.ValuesId"/> da página.</param>
/// <param name="Row">Linha dentro da página.</param>
public sealed record ReadValueParams(string ConnectionId, string ValuesId, int Row, int Column);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(InitializeResult))]
[JsonSerializable(typeof(TestConnectionParams))]
[JsonSerializable(typeof(UnlockParams))]
[JsonSerializable(typeof(ProfileParams))]
[JsonSerializable(typeof(OpenParams))]
[JsonSerializable(typeof(ConnectionParams))]
[JsonSerializable(typeof(ObjectsParams))]
[JsonSerializable(typeof(ObjectParams))]
[JsonSerializable(typeof(SearchParams))]
[JsonSerializable(typeof(TablePageParams))]
[JsonSerializable(typeof(TableCountParams))]
[JsonSerializable(typeof(ExecuteParams))]
[JsonSerializable(typeof(FetchParams))]
[JsonSerializable(typeof(ExplainParams))]
[JsonSerializable(typeof(InspectParams))]
[JsonSerializable(typeof(ReadValueParams))]
[JsonSerializable(typeof(DataReply<InitializeResult>))]
[JsonSerializable(typeof(DataReply<ServerInfo>))]
[JsonSerializable(typeof(DataReply<bool>))]
[JsonSerializable(typeof(DataReply<long>))]
[JsonSerializable(typeof(DataReply<string>))]
[JsonSerializable(typeof(DataReply<OpenResult>))]
[JsonSerializable(typeof(DataReply<IReadOnlyList<string>>))]
[JsonSerializable(typeof(DataReply<IReadOnlyList<SchemaObject>>))]
[JsonSerializable(typeof(DataReply<IReadOnlyList<ObjectDependency>>))]
[JsonSerializable(typeof(DataReply<TableDetails>))]
[JsonSerializable(typeof(DataReply<TablePage>))]
[JsonSerializable(typeof(DataReply<ExecutionResult>))]
[JsonSerializable(typeof(DataReply<ResultPage>))]
[JsonSerializable(typeof(DataReply<ExecutionPlan>))]
public sealed partial class DataJsonContext : JsonSerializerContext;