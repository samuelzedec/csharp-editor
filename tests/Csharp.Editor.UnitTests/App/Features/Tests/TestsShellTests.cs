using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Layout;
using Csharp.Editor.UnitTests.App.Features.Shell;

namespace Csharp.Editor.UnitTests.App.Features.Tests;

public sealed class TestsShellTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    [Fact(DisplayName = "Deve abrir o painel Testes pelo comando, no lugar de Problemas, e descobrir os testes")]
    [Trait("Category", "Success")]
    public async Task ToggleTests_ShouldShowPanelAndLoad()
    {
        // Arrange
        _shell.TestSession.Discovered.Add(FakeTestSession.Test("CalcTests", "Add"));
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleTests);
        await viewModel.Tests.Operation;

        // Assert
        viewModel.ToolWindows.IsTestsVisible.ShouldBeTrue();
        viewModel.ToolWindows.IsProblemsVisible.ShouldBeFalse();
        viewModel.SideBarBottom.Single(item => item.CommandId == CommandIds.ViewToggleTests).IsActive.ShouldBeTrue();
        _shell.TestSession.Calls.ShouldBe([$"load:{Path.GetFullPath(_shell.Solution)}"]);
        viewModel.Tests.Rows.ShouldNotBeEmpty();
    }

    [Fact(DisplayName = "Deve abrir o painel ao executar todos os testes com ele fechado")]
    [Trait("Category", "Success")]
    public async Task RunAll_WithPanelClosed_ShouldShowPanel()
    {
        // Arrange
        _shell.TestSession.Discovered.Add(FakeTestSession.Test("CalcTests", "Add"));
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.TestsRunAll);
        await viewModel.Tests.Operation;

        // Assert
        viewModel.ToolWindows.IsTestsVisible.ShouldBeTrue();
        _shell.TestSession.Calls.ShouldContain("runAll");
        _shell.Commands.CanExecute(CommandIds.TestsRerunLast).ShouldBeTrue();
        _shell.Commands.CanExecute(CommandIds.TestsCancel).ShouldBeFalse();
    }

    [Fact(DisplayName = "Não deve permitir executar testes sem solução aberta")]
    [Trait("Category", "Failed")]
    public async Task RunAll_WithoutSolution_ShouldBeUnavailable()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        await viewModel.InitializeAsync();

        // Act
        var executed = await _shell.Commands.ExecuteAsync(CommandIds.TestsRunAll);

        // Assert
        executed.ShouldBeFalse();
        _shell.TestSession.Calls.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve esconder Testes ao abrir Problemas ou Terminal, sem salvar a visibilidade de Testes")]
    [Trait("Category", "Success")]
    public async Task Toggles_ShouldShareBottomPanel()
    {
        // Arrange
        var layout = new ToolWindowsViewModel(_shell.Layouts, TimeSpan.Zero);

        // Act
        layout.ToggleTests();
        var bottomWithTests = layout.IsBottomVisible;
        layout.ToggleTerminal();
        await layout.Saving;

        // Assert
        bottomWithTests.ShouldBeTrue();
        layout.IsTestsVisible.ShouldBeFalse();
        layout.IsTerminalVisible.ShouldBeTrue();
        layout.IsProblemsVisible.ShouldBeFalse();
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();
}