using System.Text;
using System.Text.Json;

using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Client;

/// <summary>
/// Respostas mínimas para os requests que o servidor envia ao cliente. Sem resposta o servidor
/// espera para sempre, então todos respondem, mesmo que só com <c>null</c>.
/// </summary>
public static class DefaultServerRequestHandlers
{
    public const string RegisterCapability = "client/registerCapability";
    public const string UnregisterCapability = "client/unregisterCapability";
    public const string WorkDoneProgressCreate = "window/workDoneProgress/create";
    public const string WorkspaceConfiguration = "workspace/configuration";
    public const string ShowMessageRequest = "window/showMessageRequest";
    public const string DiagnosticRefresh = "workspace/diagnostic/refresh";

    public static void Register(JsonRpcConnection connection, Action<RegistrationParams>? onRegisterCapability = null)
    {
        connection.AddRequestHandler(RegisterCapability, (parameters, _) =>
        {
            if (onRegisterCapability is not null && parameters is { } element
                && element.Deserialize(LspJsonContext.Default.RegistrationParams) is { } registration)
                onRegisterCapability(registration);

            return ValueTask.FromResult(RequestHandlerResult.Null);
        });

        connection.AddRequestHandler(UnregisterCapability, Null);
        connection.AddRequestHandler(WorkDoneProgressCreate, Null);
        connection.AddRequestHandler(ShowMessageRequest, Null);
        connection.AddRequestHandler(DiagnosticRefresh, Null);
        connection.AddRequestHandler(WorkspaceConfiguration, (parameters, _) =>
            ValueTask.FromResult(ConfigurationDefaults(parameters)));
    }

    private static ValueTask<RequestHandlerResult> Null(JsonElement? parameters, CancellationToken cancellationToken) =>
        ValueTask.FromResult(RequestHandlerResult.Null);

    /// <summary>
    /// <c>workspace/configuration</c> exige um array com um valor por item pedido; <c>null</c> faz o
    /// servidor usar o padrão dele.
    /// </summary>
    private static RequestHandlerResult ConfigurationDefaults(JsonElement? parameters)
    {
        var count = parameters?.Deserialize(LspJsonContext.Default.ConfigurationParams)?.Items.Count ?? 0;
        var json = new StringBuilder(2 + (count * 5)).Append('[');
        for (var i = 0; i < count; i++)
            json.Append(i == 0 ? "null" : ",null");

        return RequestHandlerResult.FromJson(Encoding.UTF8.GetBytes(json.Append(']').ToString()));
    }
}