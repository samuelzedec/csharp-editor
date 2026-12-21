using Csharp.Editor.Protocol.JsonRpc;

namespace Csharp.Editor.Protocol.Lsp.Client;

/// <summary>
/// Funcionalidade que vive em cada sessão com o servidor (sincronização de documentos, diagnostics…).
/// A cada (re)início, <see cref="Configure"/> registra os handlers antes da conexão começar a ler, e
/// <see cref="OnSessionReadyAsync"/> roda depois do <c>initialized</c> (ex.: reabrir documentos).
/// </summary>
public interface ILanguageServerFeature
{
    void Configure(JsonRpcConnection connection);

    Task OnSessionReadyAsync(JsonRpcConnection connection, CancellationToken cancellationToken);

    void OnSessionEnded();
}