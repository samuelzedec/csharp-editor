using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Protocol.Dotnet;

namespace Csharp.Editor.App.Features.Running;

/// <summary>Como terminou um build pedido pela barra.</summary>
internal enum BuildOutcome
{
    Succeeded,
    Failed,
    Canceled,
}

/// <summary>
/// Compilar da barra e do menu (Fase 1E, E2): um <c>dotnet build</c> por vez, fora da UI thread, com o
/// progresso na status bar e cancelável. Os erros e avisos vão para a fonte "Build" do painel Problemas.
/// </summary>
internal sealed partial class BuildRunner(SolutionBuilder builder, IUiDispatcher ui) : ObservableObject
{
    private CancellationTokenSource? _current;

    [ObservableProperty]
    public partial bool IsBuilding { get; private set; }

    /// <summary>Texto da status bar enquanto compila; <c>null</c> parado.</summary>
    [ObservableProperty]
    public partial string? ProgressText { get; private set; }

    /// <summary>O build terminou (sem ser cancelado), com os diagnostics da saída. Chega na UI thread.</summary>
    public event Action<IReadOnlyList<EditorDiagnostic>, bool>? Finished;

    /// <summary>Compila <paramref name="path"/> (solução ou projeto); <paramref name="label"/> vai na status bar.</summary>
    public async Task<BuildOutcome> BuildAsync(string path, string label)
    {
        if (IsBuilding)
            return BuildOutcome.Canceled;

        using var cancellation = new CancellationTokenSource();
        _current = cancellation;
        IsBuilding = true;
        ProgressText = $"Compilando {label}…";
        try
        {
            var report = await Task.Run(
                () => builder.BuildAsync(
                    path,
                    progress => ui.Post(() =>
                    {
                        if (IsBuilding)
                            ProgressText = $"Compilando {label}: {Plural(progress.CompletedProjects)} ({progress.LastProject})";
                    }),
                    cancellation.Token),
                CancellationToken.None);
            Finished?.Invoke(report.Diagnostics, report.IsSuccess);
            return report.IsSuccess ? BuildOutcome.Succeeded : BuildOutcome.Failed;
        }
        catch (OperationCanceledException)
        {
            return BuildOutcome.Canceled;
        }
        finally
        {
            _current = null;
            IsBuilding = false;
            ProgressText = null;
        }
    }

    public void Cancel() => _current?.Cancel();

    private static string Plural(int projects) => projects == 1 ? "1 projeto" : $"{projects} projetos";
}