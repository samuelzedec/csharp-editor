namespace Csharp.Editor.Core.Agent;

/// <summary>Como o arquivo ficaria se o pedido do agente fosse aceito.</summary>
public static class AgentEditPreview
{
    /// <summary>
    /// Texto resultante, com quebras LF. Nulo quando o trecho a trocar não está no arquivo: o agente vai
    /// falhar ao aplicar, e não há o que mostrar no lugar certo.
    /// </summary>
    public static string? Apply(AgentPermissionRequest request, string currentText)
    {
        var current = currentText.ReplaceLineEndings("\n");
        switch (request)
        {
            case AgentWriteRequest write:
                return write.Content.ReplaceLineEndings("\n");

            case AgentEditRequest { OldText.Length: 0 } create:
                return create.NewText.ReplaceLineEndings("\n") + current;

            case AgentEditRequest edit:
                var oldText = edit.OldText.ReplaceLineEndings("\n");
                var newText = edit.NewText.ReplaceLineEndings("\n");
                var index = current.IndexOf(oldText, StringComparison.Ordinal);
                if (index < 0)
                    return null;

                return edit.ReplaceAll
                    ? current.Replace(oldText, newText, StringComparison.Ordinal)
                    : string.Concat(current.AsSpan(0, index), newText, current.AsSpan(index + oldText.Length));

            default:
                return null;
        }
    }
}