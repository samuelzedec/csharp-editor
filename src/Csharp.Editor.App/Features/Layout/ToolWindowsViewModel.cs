using CommunityToolkit.Mvvm.ComponentModel;

namespace Csharp.Editor.App.Features.Layout;

/// <summary>
/// Painéis de ferramenta (explorer, problemas, terminal, testes, executar, Claude): aberto/fechado e tamanho. Cada mudança é salva em
/// <c>layout.json</c> com debounce, para arrastar um divisor não gravar a cada pixel.
/// </summary>
internal sealed partial class ToolWindowsViewModel(ILayoutStore store, TimeSpan? saveDelay = null) : ObservableObject
{
    private readonly TimeSpan _saveDelay = saveDelay ?? TimeSpan.FromMilliseconds(400);
    private CancellationTokenSource? _pendingSave;
    private bool _loading;

    [ObservableProperty]
    public partial bool IsExplorerVisible { get; set; } = LayoutState.Default.ExplorerVisible;

    [ObservableProperty]
    public partial double ExplorerWidth { get; set; } = LayoutState.Default.ExplorerWidth;

    /// <summary>
    /// O painel da esquerda mostra o Explorer ou o Banco de dados, um de cada vez. Não é salvo: a IDE abre
    /// no Explorer.
    /// </summary>
    [ObservableProperty]
    public partial bool IsDatabaseView { get; set; }

    [ObservableProperty]
    public partial bool IsProblemsVisible { get; set; } = LayoutState.Default.ProblemsVisible;

    [ObservableProperty]
    public partial double BottomHeight { get; set; } = LayoutState.Default.BottomHeight;

    /// <summary>Terminal no painel de baixo (no lugar de Problemas). Não é salvo: abrir o terminal abre um shell.</summary>
    [ObservableProperty]
    public partial bool IsTerminalVisible { get; set; }

    /// <summary>Testes no painel de baixo. Não é salvo: abrir o painel compila e descobre os testes.</summary>
    [ObservableProperty]
    public partial bool IsTestsVisible { get; set; }

    /// <summary>Resultados do console SQL no painel de baixo. Não é salvo: só faz sentido depois de executar.</summary>
    [ObservableProperty]
    public partial bool IsResultsVisible { get; set; }

    /// <summary>Executar no painel de baixo (Fase 1E, E2). Não é salvo: só faz sentido com um processo.</summary>
    [ObservableProperty]
    public partial bool IsRunVisible { get; set; }

    /// <summary>Depurar no painel de baixo (Fase 1E, E3). Não é salvo: só faz sentido com uma sessão.</summary>
    [ObservableProperty]
    public partial bool IsDebugVisible { get; set; }

    public bool IsBottomVisible => IsProblemsVisible || IsTerminalVisible || IsTestsVisible || IsResultsVisible || IsRunVisible || IsDebugVisible;
    [ObservableProperty]
    public partial bool IsClaudeVisible { get; set; } = LayoutState.Default.ClaudeVisible;

    [ObservableProperty]
    public partial double ClaudeWidth { get; set; } = LayoutState.Default.ClaudeWidth;

    /// <summary>Ordem dos ícones da barra lateral (Fase 1D, E6).</summary>
    [ObservableProperty]
    public partial SideBarOrder SideBarOrder { get; private set; } = SideBarOrder.Default;

    /// <summary>Última gravação agendada (os testes aguardam por ela).</summary>
    public Task Saving { get; private set; } = Task.CompletedTask;

    public LayoutState State => new LayoutState
    {
        ExplorerVisible = IsExplorerVisible,
        ExplorerWidth = ExplorerWidth,
        ProblemsVisible = IsProblemsVisible,
        BottomHeight = BottomHeight,
        ClaudeVisible = IsClaudeVisible,
        ClaudeWidth = ClaudeWidth,
        SideBarTop = SideBarOrder.SameAs(SideBarOrder.Default) ? null : SideBarOrder.Top,
        SideBarBottom = SideBarOrder.SameAs(SideBarOrder.Default) ? null : SideBarOrder.Bottom,
    }.Normalize();

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var state = await store.LoadAsync(cancellationToken);
        _loading = true;
        try
        {
            (IsExplorerVisible, ExplorerWidth) = (state.ExplorerVisible, state.ExplorerWidth);
            (IsProblemsVisible, BottomHeight) = (state.ProblemsVisible, state.BottomHeight);
            (IsClaudeVisible, ClaudeWidth) = (state.ClaudeVisible, state.ClaudeWidth);
            SideBarOrder = SideBarOrder.Resolve(state.SideBarTop, state.SideBarBottom);
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>Mostra o Explorer; se ele já está à vista, esconde o painel.</summary>
    public void ToggleExplorer() => ToggleSide(database: false);

    /// <summary>Mostra o Banco de dados no painel da esquerda; se ele já está à vista, esconde o painel.</summary>
    public void ToggleDatabase() => ToggleSide(database: true);

    private void ToggleSide(bool database)
    {
        if (IsExplorerVisible && IsDatabaseView == database)
        {
            IsExplorerVisible = false;
            return;
        }

        IsDatabaseView = database;
        IsExplorerVisible = true;
    }

    /// <summary>Problemas, Terminal, Testes e Resultados dividem o painel de baixo: mostrar um esconde os outros.</summary>
    public void ToggleProblems()
    {
        if (IsProblemsVisible)
        {
            IsProblemsVisible = false;
            return;
        }

        (IsTerminalVisible, IsTestsVisible, IsResultsVisible, IsRunVisible, IsDebugVisible) = (false, false, false, false, false);
        IsProblemsVisible = true;
    }

    public void ToggleTerminal()
    {
        if (IsTerminalVisible)
        {
            IsTerminalVisible = false;
            return;
        }

        (IsProblemsVisible, IsTestsVisible, IsResultsVisible, IsRunVisible, IsDebugVisible) = (false, false, false, false, false);
        IsTerminalVisible = true;
    }

    public void ToggleTests()
    {
        if (IsTestsVisible)
        {
            IsTestsVisible = false;
            return;
        }

        ShowTests();
    }

    /// <summary>Mostra Testes (executar um teste com o painel fechado abre o painel).</summary>
    public void ShowTests()
    {
        (IsProblemsVisible, IsTerminalVisible, IsResultsVisible, IsRunVisible, IsDebugVisible) = (false, false, false, false, false);
        IsTestsVisible = true;
    }

    public void ToggleResults()
    {
        if (IsResultsVisible)
        {
            IsResultsVisible = false;
            return;
        }

        ShowResults();
    }

    /// <summary>Mostra os resultados sem alternar (ao executar uma instrução).</summary>
    public void ShowResults()
    {
        (IsProblemsVisible, IsTerminalVisible, IsTestsVisible, IsRunVisible, IsDebugVisible) = (false, false, false, false, false);
        IsResultsVisible = true;
    }

    public void ToggleRun()
    {
        if (IsRunVisible)
        {
            IsRunVisible = false;
            return;
        }

        ShowRun();
    }

    /// <summary>Mostra Executar sem alternar (ao executar uma configuração).</summary>
    public void ShowRun()
    {
        (IsProblemsVisible, IsTerminalVisible, IsTestsVisible, IsResultsVisible, IsDebugVisible) = (false, false, false, false, false);
        IsRunVisible = true;
    }

    public void ToggleDebug()
    {
        if (IsDebugVisible)
        {
            IsDebugVisible = false;
            return;
        }

        ShowDebug();
    }

    /// <summary>Mostra Depurar sem alternar (ao começar a depurar).</summary>
    public void ShowDebug()
    {
        (IsProblemsVisible, IsTerminalVisible, IsTestsVisible, IsResultsVisible, IsRunVisible) = (false, false, false, false, false);
        IsDebugVisible = true;
    }

    /// <summary>Mostra Problemas sem alternar (build com erro).</summary>
    public void ShowProblems()
    {
        (IsTerminalVisible, IsTestsVisible, IsResultsVisible, IsRunVisible, IsDebugVisible) = (false, false, false, false, false);
        IsProblemsVisible = true;
    }

    /// <summary>Solta o ícone arrastado na fenda <paramref name="index"/> do grupo (contada com o ícone no lugar antigo).</summary>
    public void MoveSideBarItem(string commandId, SideBarGroup group, int index)
    {
        var moved = SideBarOrder.Move(commandId, group, index);
        if (!moved.SameAs(SideBarOrder))
            SideBarOrder = moved;
    }

    public void ResetSideBarOrder()
    {
        if (!SideBarOrder.SameAs(SideBarOrder.Default))
            SideBarOrder = SideBarOrder.Default;
    }

    /// <summary>Tamanho vindo do divisor; ignorado se o painel estiver escondido ou o valor for inválido.</summary>
    public void ResizeExplorer(double width)
    {
        if (IsExplorerVisible && width > 0)
            ExplorerWidth = Math.Clamp(width, LayoutState.MinExplorerWidth, LayoutState.MaxExplorerWidth);
    }

    public void ResizeClaude(double width)
    {
        if (IsClaudeVisible && width > 0)
            ClaudeWidth = Math.Clamp(width, LayoutState.MinClaudeWidth, LayoutState.MaxClaudeWidth);
    }

    public void ResizeBottom(double height)
    {
        if (IsBottomVisible && height > 0)
            BottomHeight = Math.Clamp(height, LayoutState.MinBottomHeight, LayoutState.MaxBottomHeight);
    }

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is nameof(Saving) or nameof(State) or nameof(IsTerminalVisible) or nameof(IsTestsVisible) or nameof(IsResultsVisible) or nameof(IsRunVisible) or nameof(IsDebugVisible) or nameof(IsDatabaseView))
            return;

        _pendingSave?.Cancel();
        _pendingSave = new CancellationTokenSource();
        Saving = SaveLaterAsync(State, _pendingSave.Token);
    }

    private async Task SaveLaterAsync(LayoutState state, CancellationToken cancellationToken)
    {
        try
        {
            if (_saveDelay > TimeSpan.Zero)
                await Task.Delay(_saveDelay, cancellationToken);

            await store.SaveAsync(state, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
    }
}