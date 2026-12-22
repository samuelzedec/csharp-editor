namespace Csharp.Editor.App.Features.Explorer;

/// <summary>Arquivo ou pasta renomeado no disco pelo explorer: as abas abertas acompanham o novo caminho.</summary>
internal sealed record ExplorerItemMoved(string From, string To, bool IsDirectory);

/// <summary>Arquivo ou pasta mandado para a Lixeira pelo explorer: as abas dele fecham.</summary>
internal sealed record ExplorerItemTrashed(string Path, bool IsDirectory);