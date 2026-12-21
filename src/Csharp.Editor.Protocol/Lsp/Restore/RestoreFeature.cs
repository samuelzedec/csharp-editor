using Csharp.Editor.Core.Common;
using Csharp.Editor.Protocol.JsonRpc;
using Csharp.Editor.Protocol.Lsp.Client;
using Csharp.Editor.Protocol.Lsp.Messages;

namespace Csharp.Editor.Protocol.Lsp.Restore;

/// <summary>Restore manual de pacotes (<c>workspace/_roslyn_restore</c>), pedido pelo comando Restaurar pacotes.</summary>
public sealed class RestoreFeature : ILanguageServerFeature
{
    private JsonRpcConnection? _connection;

    public void Configure(JsonRpcConnection connection)
    {
    }

    public Task OnSessionReadyAsync(JsonRpcConnection connection, CancellationToken cancellationToken)
    {
        _connection = connection;
        return Task.CompletedTask;
    }

    public void OnSessionEnded() => _connection = null;

    /// <summary>
    /// Pede ao servidor um <c>dotnet restore</c> dos projetos (lista vazia = todos), mesmo com
    /// <c>project.assets.json</c> já existente. A saída chega pelo <c>window/logMessage</c>, de onde o
    /// <see cref="Diagnostics.DiagnosticsFeature"/> tira os erros <c>NU*</c>. Devolve se o restore passou.
    /// </summary>
    public async Task<Result<bool>> RestoreAsync(IReadOnlyList<string> projectFilePaths, CancellationToken cancellationToken)
    {
        if (_connection is not { } connection)
            return Error.Unavailable("O servidor de linguagem ainda não está pronto.", Language.LanguageCodes.Unavailable);

        var response = await connection.SendRequestAsync(
            RoslynMethods.Restore,
            new RestoreParams { ProjectFilePaths = projectFilePaths },
            LspJsonContext.Default.RestoreParams,
            LspJsonContext.Default.RestoreResult,
            cancellationToken).ConfigureAwait(false);
        return response.IsFailure ? response.Error : Result<bool>.Success(response.Value?.Success == true);
    }
}