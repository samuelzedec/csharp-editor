using System.Reflection;
using System.Text.Json.Serialization.Metadata;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Data;
using Csharp.Editor.Data;
using Csharp.Editor.Protocol.Data;
using Csharp.Editor.Protocol.JsonRpc;

namespace Csharp.Editor.Data.Server;

/// <summary>Liga os métodos do protocolo (<see cref="DataMethods"/>) ao <see cref="DataService"/>.</summary>
internal sealed class DataServerHost(DataService service)
{
    private static DataJsonContext Json => DataJsonContext.Default;

    public static string Version =>
        typeof(DataServerHost).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";

    public void Register(JsonRpcConnection connection)
    {
        Handle(connection, DataMethods.Initialize, Json.ConnectionParams, Json.DataReplyInitializeResult,
            (_, _) => Task.FromResult<Result<InitializeResult>>(new InitializeResult(Version, service.Engines)));

        Handle(connection, DataMethods.TestConnection, Json.TestConnectionParams, Json.DataReplyServerInfo,
            (request, cancellationToken) => service.TestAsync(request.Profile, request.Password, cancellationToken));

        Handle(connection, DataMethods.Unlock, Json.UnlockParams, Json.DataReplyBoolean,
            (request, _) => Task.FromResult(service.Unlock(request.ProfileId, request.Password, request.Remember)));

        Handle(connection, DataMethods.Forget, Json.ProfileParams, Json.DataReplyBoolean,
            (request, _) => Task.FromResult(service.Forget(request.ProfileId)));

        Handle(connection, DataMethods.Open, Json.OpenParams, Json.DataReplyOpenResult, async (request, cancellationToken) =>
        {
            var opened = await service.OpenAsync(request.Profile, cancellationToken).ConfigureAwait(false);
            return opened.IsSuccess
                ? new OpenResult(opened.Value.Id, opened.Value.Server, opened.Value.CurrentSchema, opened.Value.Capabilities)
                : Result<OpenResult>.Fail(opened.Error);
        });

        Handle(connection, DataMethods.Close, Json.ConnectionParams, Json.DataReplyBoolean,
            (request, _) => service.CloseAsync(request.ConnectionId));

        Handle(connection, DataMethods.Schemas, Json.ConnectionParams, Json.DataReplyIReadOnlyListString,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.SchemasAsync(cancellationToken)));

        Handle(connection, DataMethods.Objects, Json.ObjectsParams, Json.DataReplyIReadOnlyListSchemaObject,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.ObjectsAsync(request.Schema, request.Kind, cancellationToken)));

        Handle(connection, DataMethods.Table, Json.ObjectParams, Json.DataReplyTableDetails,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.TableAsync(request.Schema, request.Name, cancellationToken)));

        Handle(connection, DataMethods.Ddl, Json.ObjectParams, Json.DataReplyString,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.DdlAsync(new SchemaObject(request.Schema, request.Name, request.Kind), cancellationToken)));

        Handle(connection, DataMethods.Dependencies, Json.ObjectParams, Json.DataReplyIReadOnlyListObjectDependency,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.DependenciesAsync(new SchemaObject(request.Schema, request.Name, request.Kind), cancellationToken)));

        Handle(connection, DataMethods.Search, Json.SearchParams, Json.DataReplyIReadOnlyListSchemaObject,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.SearchAsync(request.Text, request.Schema, request.Limit, cancellationToken)));

        Handle(connection, DataMethods.TablePage, Json.TablePageParams, Json.DataReplyTablePage, (request, cancellationToken) =>
            service.WithAsync(request.ConnectionId, async target =>
            {
                var page = await target.TablePageAsync(request.Query, request.Offset, request.PageSize, cancellationToken).ConfigureAwait(false);
                return page.IsSuccess ? new TablePage(page.Value.Columns, page.Value.Page) : Result<TablePage>.Fail(page.Error);
            }));

        Handle(connection, DataMethods.TableCount, Json.TableCountParams, Json.DataReplyInt64,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.TableCountAsync(request.Query, cancellationToken)));

        Handle(connection, DataMethods.Execute, Json.ExecuteParams, Json.DataReplyExecutionResult,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.ExecuteAsync(request.Sql, request.PageSize, request.Confirmed, cancellationToken)));

        Handle(connection, DataMethods.Fetch, Json.FetchParams, Json.DataReplyResultPage,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.FetchAsync(request.ResultId, request.PageSize, cancellationToken)));

        Handle(connection, DataMethods.ReadValue, Json.ReadValueParams, Json.DataReplyString,
            (request, _) => service.WithAsync(request.ConnectionId, target => Task.FromResult(target.ReadValue(request.ValuesId, request.Row, request.Column))));

        Handle(connection, DataMethods.Commit, Json.ConnectionParams, Json.DataReplyBoolean,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.CommitAsync(cancellationToken)));

        Handle(connection, DataMethods.Rollback, Json.ConnectionParams, Json.DataReplyBoolean,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.RollbackAsync(cancellationToken)));

        Handle(connection, DataMethods.TransactionStatus, Json.ConnectionParams, Json.DataReplyBoolean,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.HasPendingTransactionAsync(cancellationToken)));

        Handle(connection, DataMethods.Explain, Json.ExplainParams, Json.DataReplyExecutionPlan,
            (request, cancellationToken) => service.WithAsync(request.ConnectionId, target => target.ExplainAsync(request.Sql, cancellationToken)));

        Handle(connection, DataMethods.Inspect, Json.InspectParams, Json.DataReplyTablePage, (request, cancellationToken) =>
            service.WithAsync(request.ConnectionId, async target =>
            {
                var page = await target.InspectAsync(request.Sql, request.MaxRows, cancellationToken).ConfigureAwait(false);
                return page.IsSuccess ? new TablePage(page.Value.Columns, page.Value.Page) : Result<TablePage>.Fail(page.Error);
            }));
    }

    /// <summary>
    /// Registra um método. O trabalho sai da thread de leitura do protocolo antes de tocar no driver, que pode
    /// bloquear; sem parâmetros, a resposta é um erro de validação.
    /// </summary>
    private static void Handle<TParams, TResult>(
        JsonRpcConnection connection,
        string method,
        JsonTypeInfo<TParams> paramsType,
        JsonTypeInfo<DataReply<TResult>> replyType,
        Func<TParams, CancellationToken, Task<Result<TResult>>> handler) =>
        connection.AddRequestHandler(method, paramsType, replyType, async (request, cancellationToken) =>
        {
            await Task.Yield();
            if (request is null)
                return new DataReply<TResult>(default, new DataError(ErrorType.Validation, DataCodes.InvalidRequest, $"Parâmetros ausentes em {method}."));

            return DataReply<TResult>.From(await handler(request, cancellationToken).ConfigureAwait(false));
        });
}