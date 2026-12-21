using Csharp.Editor.App.Features.Settings;

using EditorConfig.Core;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Indentação efetiva de um arquivo: a do usuário, ou a do <c>.editorconfig</c> quando ele define.</summary>
internal sealed record Indentation(bool InsertSpaces, int Size, int TabWidth, bool FromEditorConfig)
{
    public string DisplayText => InsertSpaces ? $"Espaços: {Size}" : $"Tab: {TabWidth}";

    public static Indentation FromSettings(UserSettings settings) =>
        new(settings.InsertSpaces, settings.IndentSize, settings.IndentSize, FromEditorConfig: false);

    /// <summary>
    /// Lê os <c>.editorconfig</c> que cobrem o arquivo (configuração de edição, não de build: ADR-0005
    /// não se aplica). <c>indent_style</c>, <c>indent_size</c> e <c>tab_width</c> vencem o usuário.
    /// </summary>
    public static Task<Indentation> ResolveAsync(string filePath, UserSettings settings, CancellationToken cancellationToken) =>
        Task.Run(() => Resolve(filePath, settings), cancellationToken);

    public static Indentation Resolve(string filePath, UserSettings settings)
    {
        var fallback = FromSettings(settings);
        FileConfiguration config;
        try
        {
            config = new EditorConfigParser().Parse(filePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            return fallback;
        }

        var size = config.IndentSize is { IsUnset: false } indentSize ? indentSize : null;
        if (config.IndentStyle is null && size is null && config.TabWidth is null)
            return fallback;

        var insertSpaces = config.IndentStyle switch
        {
            IndentStyle.Space => true,
            IndentStyle.Tab => false,
            _ => fallback.InsertSpaces,
        };
        var tabWidth = config.TabWidth ?? size?.NumberOfColumns ?? fallback.TabWidth;
        var columns = size is { UseTabWidth: true } ? tabWidth : size?.NumberOfColumns ?? config.TabWidth ?? fallback.Size;
        return new Indentation(insertSpaces, Math.Clamp(columns, 1, 16), Math.Clamp(tabWidth, 1, 16), FromEditorConfig: true);
    }

    /// <summary>
    /// Quantos caracteres o Backspace apaga quando o texto antes do cursor é só indentação com espaços:
    /// volta até a coluna múltipla de <see cref="Size"/> anterior. Zero = comportamento normal.
    /// </summary>
    public int BackspaceLength(ReadOnlySpan<char> lineBeforeCaret)
    {
        if (!InsertSpaces || Size <= 1 || lineBeforeCaret.IsEmpty || lineBeforeCaret.ContainsAnyExcept(' '))
            return 0;

        return (lineBeforeCaret.Length - 1) % Size + 1;
    }
}