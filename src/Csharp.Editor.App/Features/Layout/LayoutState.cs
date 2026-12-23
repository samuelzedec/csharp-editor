using System.Text.Json.Serialization;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

namespace Csharp.Editor.App.Features.Layout;

/// <summary>Painéis de ferramenta abertos, seus tamanhos e a ordem da barra lateral, persistidos em <c>layout.json</c>.</summary>
internal sealed record LayoutState
{
    public const double MinExplorerWidth = 160;
    public const double MaxExplorerWidth = 900;
    public const double MinBottomHeight = 80;
    public const double MaxBottomHeight = 900;
    public const double MinClaudeWidth = 320;
    public const double MaxClaudeWidth = 1000;

    public static readonly LayoutState Default = new();

    public bool ExplorerVisible { get; init; } = true;
    public double ExplorerWidth { get; init; } = 280;
    public bool ProblemsVisible { get; init; } = true;
    public double BottomHeight { get; init; } = 200;
    public bool ClaudeVisible { get; init; }
    public double ClaudeWidth { get; init; } = 420;

    /// <summary>Ordem dos ícones de cima da barra lateral (ids de comando); <c>null</c> é a ordem padrão.</summary>
    public IReadOnlyList<string>? SideBarTop { get; init; }

    /// <summary>Ordem dos ícones de baixo da barra lateral; <c>null</c> é a ordem padrão.</summary>
    public IReadOnlyList<string>? SideBarBottom { get; init; }

    /// <summary>Corrige tamanhos fora da faixa (arquivo editado à mão ou tela menor).</summary>
    public LayoutState Normalize() => this with
    {
        ExplorerWidth = Math.Clamp(double.IsFinite(ExplorerWidth) ? ExplorerWidth : Default.ExplorerWidth, MinExplorerWidth, MaxExplorerWidth),
        BottomHeight = Math.Clamp(double.IsFinite(BottomHeight) ? BottomHeight : Default.BottomHeight, MinBottomHeight, MaxBottomHeight),
        ClaudeWidth = Math.Clamp(double.IsFinite(ClaudeWidth) ? ClaudeWidth : Default.ClaudeWidth, MinClaudeWidth, MaxClaudeWidth),
    };
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(LayoutState))]
internal sealed partial class LayoutStateJsonContext : JsonSerializerContext;

internal interface ILayoutStore
{
    Task<LayoutState> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(LayoutState state, CancellationToken cancellationToken);
}

internal sealed class LayoutStore(JsonFileStore files, AppPaths paths) : ILayoutStore
{
    private string FilePath => Path.Combine(paths.UserDataDirectory, "layout.json");

    public async Task<LayoutState> LoadAsync(CancellationToken cancellationToken) =>
        (await files.ReadAsync(FilePath, LayoutStateJsonContext.Default.LayoutState, cancellationToken) ?? LayoutState.Default).Normalize();

    public Task SaveAsync(LayoutState state, CancellationToken cancellationToken) =>
        files.WriteAsync(FilePath, state, LayoutStateJsonContext.Default.LayoutState, cancellationToken);
}