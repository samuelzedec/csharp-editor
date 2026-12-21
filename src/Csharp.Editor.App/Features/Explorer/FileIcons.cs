namespace Csharp.Editor.App.Features.Explorer;

/// <summary>
/// Escolhe o ícone (tema Symbols) de cada entrada do explorer, seguindo o mapeamento do
/// <c>symbol-icon-theme.json</c> original. Chave do recurso: <c>FileIcon.{id}</c>.
/// </summary>
internal static class FileIcons
{
    public const string Folder = "folder";
    public const string FolderOpen = "folder-open";
    public const string Default = "document";

    private static readonly Dictionary<string, string> ByFileName = new(StringComparer.OrdinalIgnoreCase)
    {
        [".gitignore"] = "git",
        [".gitattributes"] = "git",
        [".editorconfig"] = "editorconfig",
    };

    private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp",
        [".csx"] = "csharp",
        [".csproj"] = "visual-studio",
        [".sln"] = "visual-studio",
        [".slnx"] = "visual-studio",
        [".props"] = "xml",
        [".targets"] = "xml",
        [".config"] = "xml",
        [".xml"] = "xml",
        [".axaml"] = "xml",
        [".xaml"] = "xml",
        [".json"] = "brackets-yellow",
        [".md"] = "markdown",
        [".yml"] = "yaml",
        [".yaml"] = "yaml",
        [".html"] = "code-orange",
        [".css"] = "brackets-purple",
        [".js"] = "js",
        [".ts"] = "ts",
        [".png"] = "image",
        [".jpg"] = "image",
        [".jpeg"] = "image",
        [".gif"] = "image",
        [".webp"] = "image",
        [".ico"] = "image",
        [".svg"] = "image",
        [".txt"] = "text",
        [".log"] = "text",
        [".editorconfig"] = "editorconfig",
    };

    public static string For(string name, bool isDirectory, bool isExpanded)
    {
        if (isDirectory)
            return isExpanded ? FolderOpen : Folder;

        if (ByFileName.TryGetValue(name, out var byName))
            return byName;

        return ByExtension.TryGetValue(Path.GetExtension(name), out var byExtension) ? byExtension : Default;
    }
}
