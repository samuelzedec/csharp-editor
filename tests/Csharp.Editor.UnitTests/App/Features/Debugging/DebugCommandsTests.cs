using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Debugging;
using Csharp.Editor.App.Features.Shell;
using Csharp.Editor.UnitTests.App.Features.Shell;

namespace Csharp.Editor.UnitTests.App.Features.Debugging;

/// <summary>Breakpoints e painel Depurar pelos comandos da janela (Fase 1E, E3).</summary>
public sealed class DebugCommandsTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    private string ProgramFile => Path.Combine(_shell.Root, "src", "Hello.Console", "Program.cs");

    private async Task<MainWindowViewModel> OpenAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ProgramFile)!);
        await File.WriteAllTextAsync(ProgramFile, "Console.WriteLine(1);\nConsole.WriteLine(2);\n");
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        return viewModel;
    }

    public async ValueTask DisposeAsync() => await _shell.DisposeAsync();

    [Fact(DisplayName = "Deve alternar o breakpoint na linha clicada da margem")]
    [Trait("Category", "Success")]
    public async Task ToggleBreakpoint_MarginLocation_ShouldAddAndRemove()
    {
        // Arrange
        var viewModel = await OpenAsync();
        var location = new BreakpointLocation(ProgramFile, 2);

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.DebugToggleBreakpoint, location);
        var added = viewModel.Breakpoints.All.Select(breakpoint => breakpoint.Line).ToList();
        await _shell.Commands.ExecuteAsync(CommandIds.DebugToggleBreakpoint, location);

        // Assert
        added.ShouldBe([2]);
        viewModel.Breakpoints.All.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve alternar o breakpoint na linha do cursor da aba ativa pelo atalho")]
    [Trait("Category", "Success")]
    public async Task ToggleBreakpoint_WithoutLocation_ShouldUseCaretLine()
    {
        // Arrange
        var viewModel = await OpenAsync();
        var tab = (await viewModel.Editor.OpenAsync(ProgramFile)).ShouldNotBeNull();
        tab.Caret = new Csharp.Editor.Core.Text.TextPosition(1, 4);

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.DebugToggleBreakpoint);

        // Assert
        viewModel.Breakpoints.All.ShouldHaveSingleItem().Line.ShouldBe(2);
    }

    [Fact(DisplayName = "Deve mostrar o painel Depurar no lugar do painel de baixo aberto")]
    [Trait("Category", "Success")]
    public async Task ViewToggleDebug_ShouldShowExclusively()
    {
        // Arrange
        var viewModel = await OpenAsync();
        viewModel.ToolWindows.IsProblemsVisible = true;

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleDebug);

        // Assert
        viewModel.ToolWindows.IsDebugVisible.ShouldBeTrue();
        viewModel.ToolWindows.IsProblemsVisible.ShouldBeFalse();
    }

    [Fact(DisplayName = "Não deve permitir continuar nem dar passos sem o programa pausado")]
    [Trait("Category", "Failed")]
    public async Task Steps_WithoutPause_ShouldBeDisabled()
    {
        // Arrange
        await OpenAsync();

        // Act
        var available = new[] { CommandIds.DebugContinue, CommandIds.DebugStepOver, CommandIds.DebugStepInto, CommandIds.DebugStepOut }
            .Select(id => _shell.Commands.CanExecute(id));

        // Assert
        available.ShouldAllBe(canExecute => !canExecute);
    }
}