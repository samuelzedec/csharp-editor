using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Features.Welcome;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Workspace;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Shell;

/// <summary>Regressão do comportamento ao iniciar e do fechar solução (Fase 1A, E2).</summary>
public sealed class MainWindowStartupAndCloseTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();

    [Fact(DisplayName = "Deve iniciar na tela inicial sem argumento, mesmo com recentes")]
    [Trait("Category", "Success")]
    public async Task InitializeAsync_WithoutArgument_ShouldStayOnWelcomeScreen()
    {
        // Arrange
        _shell.Recents.Saved = RecentSolutionList.Empty.Touch(_shell.Solution, "Amostra", DateTimeOffset.UtcNow);
        var viewModel = _shell.CreateViewModel();

        // Act
        await viewModel.InitializeAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeFalse();
        await _shell.Host.DidNotReceive().OpenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve abrir a solução passada na linha de comando")]
    [Trait("Category", "Success")]
    public async Task InitializeAsync_WithArgument_ShouldOpenSolution()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;

        // Act
        await viewModel.InitializeAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeTrue();
        await _shell.Host.Received(1).OpenAsync(_shell.Solution, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve reabrir a última solução quando a configuração Ao iniciar pedir")]
    [Trait("Category", "Success")]
    public async Task InitializeAsync_ReopenLast_ShouldOpenMostRecent()
    {
        // Arrange
        _shell.Recents.Saved = RecentSolutionList.Empty.Touch(_shell.Solution, "Amostra", DateTimeOffset.UtcNow);
        await _shell.Settings.UpdateAsync(current => current with { OnStartup = StartupBehavior.ReopenLastSolution }, TestContext.Current.CancellationToken);
        var viewModel = _shell.CreateViewModel();

        // Act
        await viewModel.InitializeAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeTrue();
        await _shell.Host.Received(1).OpenAsync(_shell.Solution, Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve fechar abas e servidor e voltar à tela inicial com a solução no topo dos recentes")]
    [Trait("Category", "Success")]
    public async Task CloseSolutionAsync_Confirmed_ShouldReturnToWelcomeWithSolutionOnTop()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        await viewModel.Welcome.RecordOpenedAsync("/outra/Outra.slnx", "Outra", TestContext.Current.CancellationToken);
        await viewModel.Editor.OpenAsync(_shell.CreateFile("Program.cs"));
        var titleWhileOpen = viewModel.Title;

        // Act
        await viewModel.CloseSolutionAsync();

        // Assert
        titleWhileOpen.ShouldBe(Path.GetFileNameWithoutExtension(_shell.Solution));
        viewModel.Title.ShouldBe("Workspace");
        viewModel.IsSolutionOpen.ShouldBeFalse();
        viewModel.SolutionName.ShouldBeNull();
        viewModel.Editor.Tabs.ShouldBeEmpty();
        viewModel.StatusBar.Status.ShouldBe(ServerStatus.Stopped);
        await _shell.Host.Received(1).CloseAsync(Arg.Any<CancellationToken>());
        _shell.Recents.Saved.Items[0].Path.ShouldBe(Path.GetFullPath(_shell.Solution));
    }

    [Fact(DisplayName = "Deve manter a solução aberta quando o usuário cancelar a confirmação de arquivos não salvos")]
    [Trait("Category", "Failed")]
    public async Task CloseSolutionAsync_Cancelled_ShouldKeepEverythingOpen()
    {
        // Arrange
        _shell.Dialogs.SaveChoice = SaveChoice.Cancel;
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var document = await viewModel.Editor.OpenAsync(_shell.CreateFile("Program.cs"));
        document!.Document.Insert(0, "// alterado\n");

        // Act
        await viewModel.CloseSolutionAsync();

        // Assert
        viewModel.IsSolutionOpen.ShouldBeTrue();
        viewModel.Editor.Tabs.Count.ShouldBe(1);
        await _shell.Host.DidNotReceive().CloseAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve fechar a solução atual antes de abrir um recente pelo menu")]
    [Trait("Category", "Success")]
    public async Task OpenRecentAsync_WithSolutionOpen_ShouldCloseThenOpen()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var other = _shell.CreateFile("Outra.slnx", "<Solution />");

        // Act
        await viewModel.OpenRecentAsync(other);

        // Assert
        Received.InOrder(() =>
        {
            _shell.Host.CloseAsync(Arg.Any<CancellationToken>());
            _shell.Host.OpenAsync(other, Arg.Any<CancellationToken>());
        });
        viewModel.IsSolutionOpen.ShouldBeTrue();
    }

    public ValueTask DisposeAsync() => _shell.DisposeAsync();
}