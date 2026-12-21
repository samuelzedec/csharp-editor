namespace Csharp.Editor.App.Features.Explorer;

/// <summary>Como o explorer apresenta a solução aberta (como no Rider).</summary>
internal enum ExplorerMode
{
    Solution,
    FileSystem,
}

internal sealed record ExplorerModeOption(ExplorerMode Mode, string Title)
{
    public static readonly IReadOnlyList<ExplorerModeOption> All =
    [
        new(ExplorerMode.Solution, "Solução"),
        new(ExplorerMode.FileSystem, "Sistema de arquivos"),
    ];

    public static ExplorerModeOption For(ExplorerMode mode) => All.First(option => option.Mode == mode);
}