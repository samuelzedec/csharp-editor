using System.Text.Json;

using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Editing;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Editing;

/// <summary>
/// Responde <c>workspace/applyEdit</c>: converte o edit e entrega ao <see cref="Handler"/> (o App aplica
/// nos buffers e no disco). Sem handler, ou com falha, responde <c>applied: false</c> com o motivo.
/// </summary>
public sealed class WorkspaceEditFeature : ILanguageServerFeature
{
    public const string ApplyEditMethod = "workspace/applyEdit";

    /// <summary>Aplica a edição; definido pelo App na inicialização.</summary>
    public Func<WorkspaceChange, CancellationToken, Task<Result>>? Handler { get; set; }

    public void Configure(JsonRpcConnection connection) =>
        connection.AddRequestHandler(ApplyEditMethod, async (parameters, cancellationToken) =>
        {
            var result = await ApplyAsync(parameters, cancellationToken).ConfigureAwait(false);
            var response = new ApplyWorkspaceEditResult { Applied = result.IsSuccess, FailureReason = result.IsFailure ? result.Error.Message : null };
            return RequestHandlerResult.FromJson(JsonSerializer.SerializeToUtf8Bytes(response, LspJsonContext.Default.ApplyWorkspaceEditResult));
        });

    public Task OnSessionReadyAsync(JsonRpcConnection connection, CancellationToken cancellationToken) => Task.CompletedTask;

    public void OnSessionEnded()
    {
    }

    /// <summary>Converte e aplica um <c>workspace/applyEdit</c> (exposto para teste sem conexão).</summary>
    public async Task<Result> ApplyAsync(JsonElement? parameters, CancellationToken cancellationToken)
    {
        if (parameters?.Deserialize(LspJsonContext.Default.ApplyWorkspaceEditParams) is not { } request)
            return Error.Protocol("workspace/applyEdit sem parâmetros.", WorkspaceEditMapper.InvalidEditCode);

        var change = WorkspaceEditMapper.ToChange(request.Edit);
        if (change.IsFailure)
            return change.Error;

        return Handler is { } handler
            ? await handler(change.Value!, cancellationToken).ConfigureAwait(false)
            : Error.Unavailable("A IDE ainda não está pronta para aplicar edições.", "workspace_edit.no_handler");
    }
}