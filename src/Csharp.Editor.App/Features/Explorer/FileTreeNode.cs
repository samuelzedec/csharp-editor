using CommunityToolkit.Mvvm.ComponentModel;

namespace Csharp.Editor.App.Features.Explorer;

/// <summary>
/// Linha do explorer. A árvore é exibida como lista plana (virtualizada); <see cref="Depth"/> define o recuo.
/// </summary>
internal sealed partial class FileTreeNode(string fullPath, bool isDirectory, int depth) : ObservableObject
{
    public const double IndentPerLevel = 14;

    public string FullPath { get; } = fullPath;
    public string Name { get; } = Path.GetFileName(fullPath);
    public bool IsDirectory { get; } = isDirectory;
    public int Depth { get; } = depth;
    public double IndentWidth => Depth * IndentPerLevel;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Glyph), nameof(Icon))]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    public string Glyph => IsDirectory ? (IsExpanded ? "▾" : "▸") : " ";

    public string Icon => FileIcons.For(Name, IsDirectory, IsExpanded);

    public string Extension => IsDirectory ? string.Empty : Path.GetExtension(FullPath).ToLowerInvariant();
}
