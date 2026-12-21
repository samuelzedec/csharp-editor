using Csharp.Editor.App.Features.Settings;

using EditorConfig.Core;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Indentação efetiva de um arquivo: a do usuário, ou a do <c>.editorconfig</c> quando ele define.
/// <see cref="EditorConfigPath"/> é o <c>.editorconfig</c> mais próximo do arquivo que define a indentação.
/// </summary>
internal sealed record Indentation(bool InsertSpaces, int Size, int TabWidth, string? EditorConfigPath = null)
{
    private static readonly string[] IndentKeys = ["indent_style", "indent_size", "tab_width"];

    public bool FromEditorConfig => EditorConfigPath is not null;

    public string DisplayText => InsertSpaces ? $"Espaços: {Size}" : $"Tab: {TabWidth}";

    /// <summary>De onde vem a indentação, com o caminho relativo à solução quando possível.</summary>
    public string DescribeSource(string? rootDirectory)
    {
        if (EditorConfigPath is not { } path)
            return "Configuração do usuário";

        var shown = rootDirectory is not null && Path.GetRelativePath(rootDirectory, path) is var relative && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative)
            ? relative.Replace(Path.DirectorySeparatorChar, '/')
            : path;
        return $"Definido por {shown}";
    }

    public static Indentation FromSettings(UserSettings settings) =>
        new(settings.InsertSpaces, settings.IndentSize, settings.IndentSize);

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
        return new Indentation(insertSpaces, Math.Clamp(columns, 1, 16), Math.Clamp(tabWidth, 1, 16), SourceOf(filePath));
    }

    /// <summary>
    /// O <c>.editorconfig</c> mais próximo do arquivo com uma seção que se aplica a ele e define
    /// <c>indent_style</c>, <c>indent_size</c> ou <c>tab_width</c>.
    /// </summary>
    private static string SourceOf(string filePath)
    {
        var parser = new EditorConfigParser();
        var files = parser.GetConfigurationFilesTillRoot(filePath).OrderByDescending(file => file.Directory.Length);
        foreach (var file in files)
        {
            var single = parser.Parse(filePath, [file]);
            if (IndentKeys.Any(single.Properties.ContainsKey))
                return Path.Combine(file.Directory, parser.ConfigFileName);
        }

        return Path.Combine(Path.GetDirectoryName(filePath) ?? string.Empty, parser.ConfigFileName);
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