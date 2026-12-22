using CommunityToolkit.Mvvm.ComponentModel;

namespace Csharp.Editor.App.Features.Explorer;

internal enum FileTreeNodeKind
{
    Solution,
    SolutionFolder,
    Project,
    Folder,
    File,
}

/// <summary>
/// Linha do explorer. A árvore é exibida como lista plana (virtualizada); <see cref="Depth"/> define o recuo.
/// Nós virtuais (solução, pasta de solução) e arquivos com aninhados trazem os filhos prontos em
/// <see cref="PresetChildren"/>; pastas e projetos carregam os filhos do disco ao expandir.
/// </summary>
internal sealed partial class FileTreeNode : ObservableObject
{
    public const double IndentPerLevel = 14;

    public FileTreeNode(string fullPath, FileTreeNodeKind kind, int depth, string? name = null, IReadOnlyList<FileTreeNode>? presetChildren = null)
    {
        FullPath = fullPath;
        Kind = kind;
        Depth = depth;
        Name = name ?? Path.GetFileName(fullPath);
        PresetChildren = presetChildren;
    }

    /// <summary>Caminho no disco: pasta, arquivo ou o arquivo do projeto/solução. Pasta de solução usa um caminho virtual.</summary>
    public string FullPath { get; }
    public FileTreeNodeKind Kind { get; }
    public string Name { get; }
    public int Depth { get; }
    public IReadOnlyList<FileTreeNode>? PresetChildren { get; }

    public bool IsFile => Kind == FileTreeNodeKind.File;
    public bool IsExpandable => !IsFile || PresetChildren is { Count: > 0 };
    public bool IsContainer => Kind is FileTreeNodeKind.Folder or FileTreeNodeKind.SolutionFolder;
    public bool IsBold => Kind is FileTreeNodeKind.Solution or FileTreeNodeKind.Project;
    public double IndentWidth => Depth * IndentPerLevel;

    /// <summary>Pasta cujo conteúdo o nó mostra (projeto → pasta do .csproj); <c>null</c> em nós virtuais e arquivos.</summary>
    public string? ContentDirectory => Kind switch
    {
        FileTreeNodeKind.Folder => FullPath,
        FileTreeNodeKind.Project => Path.GetDirectoryName(FullPath),
        _ => null,
    };

    /// <summary>Pasta do nó: onde "Abrir no terminal" abre e onde "Novo arquivo" cria.</summary>
    public string? FolderPath => Kind switch
    {
        FileTreeNodeKind.Folder => FullPath,
        FileTreeNodeKind.SolutionFolder => null,
        _ when Directory.Exists(FullPath) => FullPath,
        _ => Path.GetDirectoryName(FullPath),
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph), nameof(Icon))]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>Linha provisória de "Novo arquivo" ou "Nova pasta": só existe enquanto o nome é digitado.</summary>
    public bool IsDraft { get; init; }

    /// <summary>Arquivo ou pasta de verdade no disco, que dá para renomear e mandar para a Lixeira.</summary>
    public bool IsFileSystemItem => !IsDraft && Kind is FileTreeNodeKind.File or FileTreeNodeKind.Folder;

    /// <summary>O nome está sendo digitado no próprio item (renomear ou criar).</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    [ObservableProperty]
    public partial string EditText { get; set; } = string.Empty;

    /// <summary>Por que o nome digitado não serve (vazio, inválido, já existe); some ao digitar de novo.</summary>
    [ObservableProperty]
    public partial string? EditError { get; set; }

    partial void OnEditTextChanged(string value) => EditError = null;

    public string EditWatermark => !IsDraft ? string.Empty : Kind == FileTreeNodeKind.Folder ? "Nome da pasta" : "Nome do arquivo, com extensão";

    /// <summary>O nó é, ou contém, um arquivo com erro: o nome ganha sublinhado ondulado.</summary>
    [ObservableProperty]
    public partial bool HasErrors { get; set; }

    /// <summary>Calcula <see cref="HasErrors"/> pelo índice; pastas de solução olham os filhos.</summary>
    public bool ComputeHasErrors(Csharp.Editor.Core.Diagnostics.ErrorIndex errors) => errors.IsEmpty ? false : Kind switch
    {
        FileTreeNodeKind.Solution => true,
        FileTreeNodeKind.File => errors.FileHasError(FullPath) || (PresetChildren?.Any(child => child.ComputeHasErrors(errors)) ?? false),
        FileTreeNodeKind.SolutionFolder => PresetChildren?.Any(child => child.ComputeHasErrors(errors)) ?? false,
        _ => ContentDirectory is { } directory && errors.DirectoryHasError(directory),
    };

    public string Glyph => IsExpandable ? (IsExpanded ? "▾" : "▸") : " ";

    public string Icon => Kind switch
    {
        FileTreeNodeKind.Solution => FileIcons.Solution,
        FileTreeNodeKind.Project => FileIcons.Project,
        FileTreeNodeKind.Folder or FileTreeNodeKind.SolutionFolder => FileIcons.For(Name, isDirectory: true, IsExpanded),
        _ => FileIcons.For(Name, isDirectory: false, isExpanded: false),
    };

    public string Extension => IsFile ? Path.GetExtension(FullPath).ToLowerInvariant() : string.Empty;

    /// <summary>Identidade estável entre recargas, para preservar expansão e seleção.</summary>
    public string Key => $"{Kind}:{FullPath}";
}