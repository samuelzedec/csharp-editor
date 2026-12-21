namespace Csharp.Editor.App.Features.Explorer;

/// <summary>
/// Escolhe o ícone de cada entrada do explorer a partir das tabelas geradas do tema Symbols
/// (<see cref="SymbolsIconMap"/>): nome exato, prefixo de nome, extensão (da mais longa para a mais
/// curta, como <c>d.ts</c> antes de <c>ts</c>) e por fim o ícone genérico. Chave do recurso: <c>FileIcon.{id}</c>.
/// </summary>
internal static class FileIcons
{
    public const string Folder = SymbolsIconMap.DefaultFolder;
    public const string FolderOpen = SymbolsIconMap.DefaultFolderExpanded;
    public const string Default = SymbolsIconMap.DefaultFile;

    /// <summary>Nó da solução no modo Solução.</summary>
    public const string Solution = "visual-studio";

    /// <summary>Nó de projeto no modo Solução: pasta com selo C# (ícone próprio), diferente do da solução.</summary>
    public const string Project = "net-project";

    public static string For(string name, bool isDirectory, bool isExpanded, bool isRoot = false)
    {
        if (isDirectory)
            return ForFolder(name, isExpanded, isRoot);

        if (SymbolsIconMap.FileNames.TryGetValue(name, out var byName))
            return byName;

        foreach (var (prefix, id) in SymbolsIconMap.FileNamePrefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return id;
        }

        for (var dot = name.Length > 1 ? name.IndexOf('.', 1) : -1; dot >= 0; dot = name.IndexOf('.', dot + 1))
        {
            if (SymbolsIconMap.FileExtensions.TryGetValue(name[(dot + 1)..], out var byExtension))
                return byExtension;
        }

        if (name.StartsWith('.') && SymbolsIconMap.FileExtensions.TryGetValue(name[1..], out var dotFile))
            return dotFile;

        return StripCopySuffix(name) is { } original ? For(original, isDirectory: false, isExpanded: false) : Default;
    }

    /// <summary>Cópias e modelos (<c>terraform.tfvars.example</c>, <c>x.tfstate.backup</c>) usam o ícone do original.</summary>
    private static string? StripCopySuffix(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 && name[(dot + 1)..].ToLowerInvariant() is "backup" or "bak" or "example" or "sample" or "template" or "dist" or "orig" or "old"
            ? name[..dot]
            : null;
    }

    private static string ForFolder(string name, bool isExpanded, bool isRoot)
    {
        if (isRoot)
            return SymbolsIconMap.RootFolderNames.TryGetValue(name, out var rootId) ? rootId : isExpanded ? FolderOpen : SymbolsIconMap.DefaultRootFolder;

        if (SymbolsIconMap.FolderNames.TryGetValue(name, out var id))
            return id;

        return isExpanded ? FolderOpen : Folder;
    }
}