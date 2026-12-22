using Csharp.Editor.Core.Language;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Completar de arquivos que o servidor de linguagem não atende (o console SQL).</summary>
internal interface IDocumentCompletion
{
    bool Handles(EditorDocumentViewModel document);

    /// <param name="explicitRequest">Pedido pelo atalho, sem caractere digitado.</param>
    Task<CompletionList> CompleteAsync(EditorDocumentViewModel document, int offset, bool explicitRequest, CancellationToken cancellationToken);
}