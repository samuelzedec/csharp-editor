using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Core.Language;

/// <summary>
/// Edição que o servidor manda aplicar no documento, com o cursor depois dela: a de um item de completion
/// aceito ou a inserção automática ao digitar (<c>///</c> e Enter num comentário de documentação).
/// </summary>
/// <param name="CaretOffset">Posição absoluta do cursor no documento já editado, quando o servidor a indica.</param>
public sealed record TextEditAtCaret(TextRange Range, string NewText, bool IsSnippet, int? CaretOffset = null)
{
    /// <summary>Texto a inserir e posição do cursor dentro dele (snippet expandido; sem snippet, o fim).</summary>
    public (string Text, int Caret) Expand() => IsSnippet ? Snippet.Expand(NewText) : (NewText, NewText.Length);
}