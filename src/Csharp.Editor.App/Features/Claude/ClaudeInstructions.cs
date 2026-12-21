namespace Csharp.Editor.App.Features.Claude;

/// <summary>Orientação somada ao prompt de sistema: o que muda por estar dentro da IDE.</summary>
internal static class ClaudeInstructions
{
    public const string Text =
        """
        Você está no painel de chat do Csharp.Editor, uma IDE para .NET.
        - Cada edição de arquivo aparece como diff no editor e só é gravada se o usuário aceitar. Uma recusa é decisão dele, não uma falha da ferramenta: siga o comentário que vier junto.
        - Ao citar código, use links Markdown com caminho relativo à solução e linha, como [Order.cs:12](src/Orders/Order.cs#L12): eles abrem no editor.
        - O painel é estreito: respostas curtas, sem tabelas largas.
        """;
}