using AvaloniaEdit.Document;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Sintaxe de comentário de linha: prefixo e, para XML, sufixo.</summary>
internal sealed record CommentSyntax(string Prefix, string? Suffix = null)
{
    private static readonly CommentSyntax Slashes = new("//");
    private static readonly CommentSyntax Hash = new("#");
    private static readonly CommentSyntax Xml = new("<!--", "-->");

    /// <summary>Sintaxe pela extensão do arquivo; <c>null</c> quando o formato não tem comentário de linha.</summary>
    public static CommentSyntax? ForExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".cs" or ".csx" or ".js" or ".ts" or ".jsonc" or ".fs" => Slashes,
        ".yml" or ".yaml" or ".sh" or ".ps1" or ".toml" or ".editorconfig" or ".gitignore" or ".py" => Hash,
        ".xml" or ".axaml" or ".xaml" or ".csproj" or ".fsproj" or ".vbproj" or ".props" or ".targets" or ".slnx" or ".config" or ".resx" or ".nuspec" => Xml,
        _ => null,
    };
}

/// <summary>
/// Comentar/descomentar linhas (estilo Rider/VS Code): se toda linha não vazia do intervalo já está
/// comentada, remove; senão, comenta na menor indentação. Tudo num único passo de desfazer.
/// </summary>
internal static class LineComment
{
    public static void Toggle(TextDocument document, int selectionStart, int selectionLength, CommentSyntax syntax)
    {
        var first = document.GetLineByOffset(selectionStart);
        var last = document.GetLineByOffset(selectionStart + selectionLength);
        if (selectionLength > 0 && last.LineNumber > first.LineNumber && selectionStart + selectionLength == last.Offset)
            last = last.PreviousLine;

        var lines = new List<DocumentLine>();
        for (var line = first; line is not null && line.LineNumber <= last.LineNumber; line = line.NextLine)
        {
            if (!string.IsNullOrWhiteSpace(document.GetText(line)))
                lines.Add(line);
        }

        if (lines.Count == 0)
            return;

        var uncomment = lines.All(line => IsCommented(document.GetText(line), syntax));
        var indent = lines.Min(line => Indentation(document.GetText(line)));

        document.BeginUpdate();
        try
        {
            foreach (var line in Enumerable.Reverse(lines))
            {
                if (uncomment)
                    Uncomment(document, line, syntax);
                else
                    Comment(document, line, syntax, indent);
            }
        }
        finally
        {
            document.EndUpdate();
        }
    }

    private static int Indentation(string text) => text.Length - text.TrimStart(' ', '\t').Length;

    private static bool IsCommented(string text, CommentSyntax syntax)
    {
        var trimmed = text.Trim();
        return trimmed.StartsWith(syntax.Prefix, StringComparison.Ordinal)
            && (syntax.Suffix is null || trimmed.EndsWith(syntax.Suffix, StringComparison.Ordinal));
    }

    private static void Comment(TextDocument document, DocumentLine line, CommentSyntax syntax, int indent)
    {
        if (syntax.Suffix is { } suffix)
            document.Insert(line.EndOffset, " " + suffix);

        document.Insert(line.Offset + indent, syntax.Prefix + " ");
    }

    private static void Uncomment(TextDocument document, DocumentLine line, CommentSyntax syntax)
    {
        var text = document.GetText(line);
        if (syntax.Suffix is { } suffix)
        {
            var end = text.TrimEnd().Length;
            var suffixStart = end - suffix.Length;
            var removeFrom = suffixStart > 0 && text[suffixStart - 1] == ' ' ? suffixStart - 1 : suffixStart;
            document.Remove(line.Offset + removeFrom, end - removeFrom);
        }

        var prefixStart = Indentation(text);
        var length = syntax.Prefix.Length;
        if (prefixStart + length < text.Length && text[prefixStart + length] == ' ')
            length++;

        document.Remove(line.Offset + prefixStart, length);
    }
}