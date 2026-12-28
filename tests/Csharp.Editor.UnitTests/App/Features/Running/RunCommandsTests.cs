using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Shell;
using Csharp.Editor.Core.Running;
using Csharp.Editor.Protocol.Dotnet;
using Csharp.Editor.UnitTests.App.Features.Shell;

namespace Csharp.Editor.UnitTests.App.Features.Running;

/// <summary>Compilar, executar, parar e repetir pelos comandos da barra (Fase 1E, E2).</summary>
public sealed class RunCommandsTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    private string ProjectPath => Path.Combine(_shell.Root, "src", "Hello.Console", "Hello.Console.csproj");

    private async Task<MainWindowViewModel> OpenAsync()
    {
        _shell.Runnables.Add(new RunnableProject("Hello.Console", ProjectPath, ["net11.0"], IsWeb: false, []));
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        return viewModel;
    }

    private static async Task LayOutAsync(MainWindowViewModel viewModel)
    {
        var terminal = viewModel.RunPanel.ActiveTab.ShouldNotBeNull().Terminal;
        terminal.ViewportChanged(100, 30);
        await terminal.Starting;
    }

    [Fact(DisplayName = "Deve compilar o projeto escolhido e executar no painel Executar")]
    [Trait("Category", "Success")]
    public async Task RunStart_BuildSucceeds_ShouldRunInPanel()
    {
        // Arrange
        var viewModel = await OpenAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.RunStart);
        await LayOutAsync(viewModel);

        // Assert
        _shell.DotnetCli.Calls.ShouldHaveSingleItem().Take(2).ShouldBe(["build", RealPath.Of(ProjectPath)]);
        viewModel.ToolWindows.IsRunVisible.ShouldBeTrue();
        var process = _shell.RunProcesses.Started.ShouldHaveSingleItem();
        process.Options.Arguments.ShouldNotBeNull().Take(3).ShouldBe(["run", "--project", ProjectPath]);
        _shell.Commands.CanExecute(CommandIds.RunStop).ShouldBeTrue();
        viewModel.Problems.HasBuild.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve mostrar os erros do build em Problemas, na aba Build, sem executar")]
    [Trait("Category", "Failed")]
    public async Task RunStart_BuildFails_ShouldShowBuildProblems()
    {
        // Arrange
        var viewModel = await OpenAsync();
        var file = Path.Combine(_shell.Root, "src", "Hello.Console", "Program.cs");
        _shell.Dotnet = _ => new DotnetCommandResult(1, [$"{file}(3,1): error CS1002: ; expected [{ProjectPath}]"]);

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.RunStart);

        // Assert
        _shell.RunProcesses.Started.ShouldBeEmpty();
        viewModel.ToolWindows.IsProblemsVisible.ShouldBeTrue();
        viewModel.Problems.IsBuildSelected.ShouldBeTrue();
        viewModel.Problems.Items.ShouldHaveSingleItem().Code.ShouldBe("CS1002");
        viewModel.StatusBar.ErrorCount.ShouldBe(0);
    }

    [Fact(DisplayName = "Deve compilar a solução inteira pelo Compilar")]
    [Trait("Category", "Success")]
    public async Task RunBuild_ShouldBuildSolution()
    {
        // Arrange
        await OpenAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.RunBuild);

        // Assert
        _shell.DotnetCli.Calls.ShouldHaveSingleItem()[1].ShouldBe(RealPath.Of(_shell.Solution));
        _shell.RunProcesses.Started.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve parar o processo pelo Parar e executar de novo na mesma aba pelo Repetir")]
    [Trait("Category", "Success")]
    public async Task RunStopAndRerun_ShouldTerminateThenRestart()
    {
        // Arrange
        var viewModel = await OpenAsync();
        await _shell.Commands.ExecuteAsync(CommandIds.RunStart);
        await LayOutAsync(viewModel);

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.RunStop);
        var stopEnabled = _shell.Commands.CanExecute(CommandIds.RunStop);
        await _shell.Commands.ExecuteAsync(CommandIds.RunRerun);

        // Assert
        _shell.RunProcesses.Started[0].Terminations.ShouldBe(1);
        stopEnabled.ShouldBeFalse();
        _shell.RunProcesses.Started.Count.ShouldBe(2);
        _shell.DotnetCli.Calls.Count.ShouldBe(2);
        viewModel.RunPanel.Tabs.ShouldHaveSingleItem().IsRunning.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve habilitar Depurar com uma configuração escolhida e sem sessão de depuração")]
    [Trait("Category", "Success")]
    public async Task RunDebug_WithConfiguration_ShouldBeEnabled()
    {
        // Arrange
        await OpenAsync();

        // Act
        var canDebug = _shell.Commands.CanExecute(CommandIds.RunDebug);

        // Assert
        canDebug.ShouldBeTrue();
        _shell.Commands.CanExecute(CommandIds.DebugContinue).ShouldBeFalse();
        _shell.Commands.CanExecute(CommandIds.DebugStepOver).ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve levar ao painel Problemas os erros do build que o runner de testes faz")]
    [Trait("Category", "Success")]
    public async Task TestsBuild_ShouldFeedBuildSource()
    {
        // Arrange
        var viewModel = await OpenAsync();
        var diagnostic = Fakers.Core.EditorDiagnosticFaker.WithSeverity(Csharp.Editor.Core.Diagnostics.DiagnosticSeverity.Error).Generate();

        // Act
        _shell.TestSession.RaiseBuildFinished([diagnostic]);

        // Assert
        viewModel.Problems.HasBuild.ShouldBeTrue();
        viewModel.Problems.BuildHeader.ShouldBe("Build (1)");
    }

    [Fact(DisplayName = "Deve encerrar os processos e esquecer as abas ao fechar a solução")]
    [Trait("Category", "Success")]
    public async Task CloseSolution_ShouldCloseRunTabs()
    {
        // Arrange
        var viewModel = await OpenAsync();
        await _shell.Commands.ExecuteAsync(CommandIds.RunStart);
        await LayOutAsync(viewModel);

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.SolutionClose);

        // Assert
        _shell.RunProcesses.Started.ShouldHaveSingleItem().IsDisposed.ShouldBeTrue();
        viewModel.RunPanel.Tabs.ShouldBeEmpty();
        viewModel.ToolWindows.IsRunVisible.ShouldBeFalse();
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();
}