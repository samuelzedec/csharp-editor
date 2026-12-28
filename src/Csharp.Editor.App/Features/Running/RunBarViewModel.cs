using System.Collections.ObjectModel;

using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.Core.Running;
using Csharp.Editor.Debugging.Running;
using Csharp.Editor.Protocol.Roslyn;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.App.Features.Running;

/// <summary>
/// Barra de execução: as configurações dos projetos executáveis da solução e a escolhida, salva por
/// solução, com os botões Executar, Depurar e Parar (comandos do registro, preenchidos pelo shell).
/// </summary>
internal sealed partial class RunBarViewModel(IRunnableProjectLocator locator, IRunSelectionStore store, ILogger<RunBarViewModel>? logger = null) : ObservableObject
{
    private readonly ILogger _logger = logger ?? NullLogger<RunBarViewModel>.Instance;
    private CancellationTokenSource? _loading;
    private string? _solutionKey;
    private bool _applying;

    public ObservableCollection<RunConfiguration> Configurations { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Placeholder), nameof(HasConfigurations))]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    public partial RunConfiguration? Selected { get; set; }

    [ObservableProperty]
    public partial bool IsSelectorOpen { get; set; }

    public bool HasConfigurations => Configurations.Count > 0;

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? StartCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? DebugCommand { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? StopCommand { get; set; }

    [ObservableProperty]
    public partial string StartTip { get; set; } = "Executar";

    [ObservableProperty]
    public partial string DebugTip { get; set; } = "Depurar (chega na próxima etapa)";

    [ObservableProperty]
    public partial string StopTip { get; set; } = "Parar";

    public string Placeholder => IsLoading ? "Procurando projetos…" : HasConfigurations ? string.Empty : "Nenhum projeto executável";

    /// <summary>Procura os executáveis de <paramref name="target"/> e volta à última escolha dela.</summary>
    public async Task LoadAsync(SolutionTarget target)
    {
        var loading = Restart();
        var token = loading.Token;
        var key = target.SolutionPath ?? target.RootDirectory;
        _solutionKey = key;
        IsLoading = true;
        try
        {
            var projects = await locator.FindAsync(target.SolutionPath, target.ProjectPaths, token);
            var saved = (await store.LoadAsync(token)).Of(key);
            if (token.IsCancellationRequested)
                return;

            Apply(RunConfiguration.From(projects), saved);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        finally
        {
            if (_loading == loading)
                IsLoading = false;
        }
    }

    /// <summary>Esquece a solução fechada.</summary>
    public void Clear()
    {
        Restart();
        _solutionKey = null;
        IsLoading = false;
        Apply([], null);
    }

    /// <summary>Abre a lista do seletor (comando <c>run.selectConfiguration</c>).</summary>
    public void OpenSelector() => IsSelectorOpen = HasConfigurations;

    partial void OnSelectedChanged(RunConfiguration? value)
    {
        if (_applying || value is null || _solutionKey is not { } key)
            return;

        _ = SaveAsync(key, value.Selection);
    }

    private void Apply(IReadOnlyList<RunConfiguration> configurations, RunSelection? saved)
    {
        _applying = true;
        try
        {
            Configurations.Clear();
            foreach (var configuration in configurations)
                Configurations.Add(configuration);

            Selected = RunConfiguration.Pick(configurations, saved);
        }
        finally
        {
            _applying = false;
        }

        OnPropertyChanged(nameof(HasConfigurations));
        OnPropertyChanged(nameof(Placeholder));
    }

    private async Task SaveAsync(string key, RunSelection selection)
    {
        try
        {
            var selections = await store.LoadAsync(CancellationToken.None);
            await store.SaveAsync(selections.With(key, selection), CancellationToken.None);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(_logger, key, exception.Message);
        }
    }

    private CancellationTokenSource Restart()
    {
        _loading?.Cancel();
        _loading = new CancellationTokenSource();
        return _loading;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Não foi possível salvar a configuração de execução de {Solution}: {Reason}")]
    private static partial void LogSaveFailed(ILogger logger, string solution, string reason);
}

/// <summary>Sem MSBuild: nenhum executável. Padrão quando a App é montada sem a barra de execução (testes).</summary>
internal sealed class NoRunnableProjects : IRunnableProjectLocator
{
    public Task<IReadOnlyList<RunnableProject>> FindAsync(string? solutionPath, IReadOnlyList<string> projectPaths, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RunnableProject>>([]);
}