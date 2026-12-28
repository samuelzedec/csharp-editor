using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Layout;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.UnitTests.App.Features.Shell;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Layout;

public sealed class ToolWindowsTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    [Fact(DisplayName = "Deve abrir e fechar explorer e problemas pelos comandos e refletir na barra lateral")]
    [Trait("Category", "Success")]
    public async Task ToggleCommands_ShouldHidePanelsAndUpdateSideBar()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleExplorer);
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleProblems);
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleProblems);
        await viewModel.ToolWindows.Saving;

        // Assert
        viewModel.ToolWindows.IsExplorerVisible.ShouldBeFalse();
        viewModel.ToolWindows.IsProblemsVisible.ShouldBeTrue();
        viewModel.SideBarTop.Single(item => item.CommandId == CommandIds.ViewToggleExplorer).IsActive.ShouldBeFalse();
        viewModel.SideBarBottom.Single(item => item.CommandId == CommandIds.ViewToggleProblems).IsActive.ShouldBeTrue();
        _shell.Layouts.Saved.ExplorerVisible.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve montar o explorer em cima, problemas, terminal, testes, executar, depurar e Claude embaixo e a engrenagem na barra de título, com o atalho no tooltip")]
    [Trait("Category", "Success")]
    public async Task InitializeAsync_ShouldBuildSideBar()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();

        // Act
        await viewModel.InitializeAsync();

        // Assert
        viewModel.SideBarTop.Select(item => item.CommandId).ShouldBe([CommandIds.ViewToggleExplorer]);
        viewModel.SideBarBottom.Select(item => item.CommandId).ShouldBe([CommandIds.ViewToggleProblems, CommandIds.ViewToggleTerminal, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug, CommandIds.ClaudeToggle]);
        viewModel.SideBarSettings.ShouldNotBeNull().CommandId.ShouldBe(CommandIds.SettingsOpen);
        viewModel.SideBarTop[0].ToolTip.ShouldStartWith("Explorer (");
        viewModel.SideBarBottom[0].ToolTip.ShouldEndWith("6)");
        viewModel.SideBarBottom[2].ToolTip.ShouldEndWith("8)");
        viewModel.Tests.RunAllTip.ShouldEndWith("R)");
        viewModel.Tests.CancelTip.ShouldEndWith("F2)");
    }

    [Fact(DisplayName = "Deve restaurar o layout salvo ao iniciar, sem regravar")]
    [Trait("Category", "Success")]
    public async Task InitializeAsync_SavedLayout_ShouldRestore()
    {
        // Arrange
        var saved = new LayoutState { ExplorerVisible = false, ExplorerWidth = 350, BottomHeight = 320 };
        _shell.Layouts.Saved = saved;
        var viewModel = _shell.CreateViewModel();

        // Act
        await viewModel.InitializeAsync();

        // Assert
        viewModel.ToolWindows.State.ShouldBe(saved);
        _shell.Layouts.Saved.ShouldBeSameAs(saved);
    }

    [Fact(DisplayName = "Deve ignorar tamanho do divisor com o painel fechado e limitar a faixa")]
    [Trait("Category", "Failed")]
    public void Resize_OutOfRangeOrHidden_ShouldClampOrIgnore()
    {
        // Arrange
        var layout = new ToolWindowsViewModel(_shell.Layouts, TimeSpan.Zero);

        // Act
        layout.ResizeExplorer(5000);
        var clamped = layout.ExplorerWidth;
        layout.ToggleProblems();
        layout.ResizeBottom(500);

        // Assert
        clamped.ShouldBe(LayoutState.MaxExplorerWidth);
        layout.BottomHeight.ShouldBe(LayoutState.Default.BottomHeight);
    }

    [Fact(DisplayName = "Deve persistir o layout em layout.json entre execuções e corrigir valores inválidos")]
    [Trait("Category", "Success")]
    public async Task LayoutStore_RoundTrip_ShouldPersistAndNormalize()
    {
        // Arrange
        var paths = new AppPaths { UserDataDirectory = Path.Combine(_shell.Root, "layout-data") };
        var store = new LayoutStore(new JsonFileStore(NullLogger<JsonFileStore>.Instance), paths);
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await store.SaveAsync(new LayoutState { ProblemsVisible = false, BottomHeight = 10 }, cancellationToken);
        var loaded = await new LayoutStore(new JsonFileStore(NullLogger<JsonFileStore>.Instance), paths).LoadAsync(cancellationToken);

        // Assert
        loaded.ProblemsVisible.ShouldBeFalse();
        loaded.BottomHeight.ShouldBe(LayoutState.MinBottomHeight);
        File.Exists(Path.Combine(paths.UserDataDirectory, "layout.json")).ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve aplicar na barra a ordem salva e gravar a nova ordem ao soltar um ícone")]
    [Trait("Category", "Success")]
    public async Task DropSideBarItem_ShouldReorderAndSave()
    {
        // Arrange
        _shell.Layouts.Saved = new LayoutState { SideBarBottom = [CommandIds.ClaudeToggle, CommandIds.ViewToggleProblems] };
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var restored = viewModel.SideBarBottom.Select(item => item.CommandId).ToList();

        // Act
        viewModel.BeginSideBarDrag();
        viewModel.DropSideBarItem(CommandIds.ViewToggleTerminal, SideBarGroup.Bottom, 0);
        await viewModel.ToolWindows.Saving;

        // Assert
        restored.ShouldBe([CommandIds.ClaudeToggle, CommandIds.ViewToggleProblems, CommandIds.ViewToggleTerminal, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug]);
        viewModel.SideBarBottom.Select(item => item.CommandId).ShouldBe([CommandIds.ViewToggleTerminal, CommandIds.ClaudeToggle, CommandIds.ViewToggleProblems, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug]);
        viewModel.IsSideBarDragging.ShouldBeFalse();
        _shell.Layouts.Saved.SideBarBottom.ShouldBe([CommandIds.ViewToggleTerminal, CommandIds.ClaudeToggle, CommandIds.ViewToggleProblems, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug, CommandIds.ViewToggleResults]);
        _shell.Layouts.Saved.SideBarTop.ShouldBe([CommandIds.ViewToggleExplorer, CommandIds.ViewToggleDatabase]);
    }

    [Fact(DisplayName = "Deve soltar no fim do grupo depois do último ícone visível quando há ferramenta sem ícone na ordem")]
    [Trait("Category", "Success")]
    public async Task DropSideBarItem_AtEndWithHiddenTool_ShouldLandAfterLastVisible()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();

        // Act
        viewModel.BeginSideBarDrag();
        viewModel.DropSideBarItem(CommandIds.ViewToggleProblems, SideBarGroup.Bottom, viewModel.SideBarBottom.Count);

        // Assert
        viewModel.SideBarBottom.Select(item => item.CommandId).ShouldBe([CommandIds.ViewToggleTerminal, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug, CommandIds.ClaudeToggle, CommandIds.ViewToggleProblems]);
        viewModel.ToolWindows.SideBarOrder.Bottom.ShouldBe([CommandIds.ViewToggleTerminal, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug, CommandIds.ViewToggleResults, CommandIds.ClaudeToggle, CommandIds.ViewToggleProblems]);
    }

    [Fact(DisplayName = "Não deve mudar a ordem ao soltar sem arrasto começado nem depois do Esc")]
    [Trait("Category", "Failed")]
    public async Task DropSideBarItem_WithoutDragOrAfterCancel_ShouldKeepOrder()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var canceled = 0;
        viewModel.SideBarDragCanceled += () => canceled++;
        var idle = _shell.Commands.CanExecute(CommandIds.SideBarCancelDrag);

        // Act
        viewModel.DropSideBarItem(CommandIds.ClaudeToggle, SideBarGroup.Top, 0);
        viewModel.BeginSideBarDrag();
        var dragging = _shell.Commands.CanExecute(CommandIds.SideBarCancelDrag);
        await _shell.Commands.ExecuteAsync(CommandIds.SideBarCancelDrag);
        viewModel.DropSideBarItem(CommandIds.ClaudeToggle, SideBarGroup.Top, 0);

        // Assert
        idle.ShouldBeFalse();
        dragging.ShouldBeTrue();
        canceled.ShouldBe(1);
        viewModel.ToolWindows.SideBarOrder.ShouldBeSameAs(SideBarOrder.Default);
        viewModel.SideBarTop.Select(item => item.CommandId).ShouldBe([CommandIds.ViewToggleExplorer]);
    }

    [Fact(DisplayName = "Deve restaurar a ordem padrão pelo comando e gravar o layout sem ordem")]
    [Trait("Category", "Success")]
    public async Task ResetOrderCommand_ShouldRestoreDefault()
    {
        // Arrange
        _shell.Layouts.Saved = new LayoutState { SideBarTop = [CommandIds.ViewToggleTests, CommandIds.ViewToggleExplorer] };
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.SideBarResetOrder);
        await viewModel.ToolWindows.Saving;

        // Assert
        viewModel.SideBarTop.Select(item => item.CommandId).ShouldBe([CommandIds.ViewToggleExplorer]);
        viewModel.SideBarBottom.Select(item => item.CommandId).ShouldBe([CommandIds.ViewToggleProblems, CommandIds.ViewToggleTerminal, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug, CommandIds.ClaudeToggle]);
        _shell.Layouts.Saved.SideBarTop.ShouldBeNull();
        _shell.Layouts.Saved.SideBarBottom.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve persistir a ordem da barra lateral em layout.json")]
    [Trait("Category", "Success")]
    public async Task LayoutStore_SideBarOrder_ShouldRoundTrip()
    {
        // Arrange
        var paths = new AppPaths { UserDataDirectory = Path.Combine(_shell.Root, "layout-order") };
        var cancellationToken = TestContext.Current.CancellationToken;
        var layout = new ToolWindowsViewModel(new LayoutStore(new JsonFileStore(NullLogger<JsonFileStore>.Instance), paths), TimeSpan.Zero);
        layout.MoveSideBarItem(CommandIds.ViewToggleTerminal, SideBarGroup.Bottom, 0);
        await layout.Saving;

        // Act
        var reopened = new ToolWindowsViewModel(new LayoutStore(new JsonFileStore(NullLogger<JsonFileStore>.Instance), paths), TimeSpan.Zero);
        await reopened.LoadAsync(cancellationToken);

        // Assert
        reopened.SideBarOrder.Bottom.ShouldBe([CommandIds.ViewToggleTerminal, CommandIds.ViewToggleProblems, CommandIds.ViewToggleTests, CommandIds.ViewToggleRun, CommandIds.ViewToggleDebug, CommandIds.ViewToggleResults, CommandIds.ClaudeToggle]);
        reopened.SideBarOrder.Top.ShouldBe([CommandIds.ViewToggleExplorer, CommandIds.ViewToggleDatabase]);
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();

    [Fact(DisplayName = "Deve trocar o painel da esquerda para o Banco de dados e esconder quando já estiver à vista")]
    [Trait("Category", "Success")]
    public void ToggleDatabase_FromExplorer_ShouldSwitchThenHide()
    {
        // Arrange
        var windows = new ToolWindowsViewModel(NSubstitute.Substitute.For<ILayoutStore>(), TimeSpan.Zero) { IsExplorerVisible = true };

        // Act
        windows.ToggleDatabase();
        var switched = (windows.IsExplorerVisible, windows.IsDatabaseView);
        windows.ToggleDatabase();

        // Assert
        switched.ShouldBe((true, true));
        windows.IsExplorerVisible.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve voltar para o Explorer sem fechar o painel quando o Banco de dados estiver à vista")]
    [Trait("Category", "Success")]
    public void ToggleExplorer_FromDatabase_ShouldSwitchBack()
    {
        // Arrange
        var windows = new ToolWindowsViewModel(NSubstitute.Substitute.For<ILayoutStore>(), TimeSpan.Zero) { IsExplorerVisible = true, IsDatabaseView = true };

        // Act
        windows.ToggleExplorer();

        // Assert
        windows.IsExplorerVisible.ShouldBeTrue();
        windows.IsDatabaseView.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve mostrar os resultados no lugar de Problemas e do Terminal")]
    [Trait("Category", "Success")]
    public void ShowResults_ProblemsVisible_ShouldReplaceBottomView()
    {
        // Arrange
        var windows = new ToolWindowsViewModel(NSubstitute.Substitute.For<ILayoutStore>(), TimeSpan.Zero) { IsProblemsVisible = true };

        // Act
        windows.ShowResults();

        // Assert
        windows.IsResultsVisible.ShouldBeTrue();
        windows.IsProblemsVisible.ShouldBeFalse();
        windows.IsBottomVisible.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve esconder os resultados ao alternar com eles visíveis")]
    [Trait("Category", "Success")]
    public void ToggleResults_Visible_ShouldHide()
    {
        // Arrange
        var windows = new ToolWindowsViewModel(NSubstitute.Substitute.For<ILayoutStore>(), TimeSpan.Zero);
        windows.ShowResults();

        // Act
        windows.ToggleResults();

        // Assert
        windows.IsResultsVisible.ShouldBeFalse();
        windows.IsBottomVisible.ShouldBeFalse();
    }
}