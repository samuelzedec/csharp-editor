using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Terminal.Emulation;
using Csharp.Editor.UnitTests.App.Features.Shell;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Terminal;

/// <summary>Um terminal do painel (Fase 1C, E3), com sessões falsas no lugar do PTY.</summary>
public sealed class TerminalInstanceTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();
    private readonly FakeTerminalLauncher _launcher = new();

    private TerminalInstanceViewModel CreatePanel(string? directory = null) =>
        new(_launcher, new ImmediateDispatcher(), NullLogger.Instance) { WorkingDirectory = directory ?? _shell.Root };

    [Fact(DisplayName = "Deve abrir o shell só depois que a view informar o tamanho, já com esse tamanho e na raiz da solução")]
    [Trait("Category", "Success")]
    public async Task Show_ThenViewport_ShouldStartWithRealSize()
    {
        // Arrange
        var panel = CreatePanel();

        // Act
        panel.Show();
        var beforeViewport = _launcher.Started.Count;
        panel.ViewportChanged(120, 30);
        await panel.Starting;

        // Assert
        beforeViewport.ShouldBe(0);
        var session = _launcher.Started.ShouldHaveSingleItem();
        (session.Options.Columns, session.Options.Rows).ShouldBe((120, 30));
        session.Options.WorkingDirectory.ShouldBe(_shell.Root);
        panel.Session.ShouldBeSameAs(session);
        panel.Title.ShouldBe("zsh");
    }

    [Fact(DisplayName = "Não deve abrir shell enquanto o painel não for mostrado")]
    [Trait("Category", "Failed")]
    public async Task Viewport_WithoutShow_ShouldNotStart()
    {
        // Arrange
        var panel = CreatePanel();

        // Act
        panel.ViewportChanged(80, 24);
        await panel.Starting;

        // Assert
        _launcher.Started.ShouldBeEmpty();
        panel.Session.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve repassar ao shell cada mudança de tamanho do painel")]
    [Trait("Category", "Success")]
    public async Task ViewportChanged_WithSession_ShouldResize()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        panel.ViewportChanged(80, 24);
        await panel.Starting;

        // Act
        panel.ViewportChanged(100, 20);

        // Assert
        _launcher.Started[0].Resizes.ShouldBe([(100, 20)]);
    }

    [Fact(DisplayName = "Deve avisar quando o shell terminar e reiniciar outro no mesmo tamanho")]
    [Trait("Category", "Success")]
    public async Task Exit_ThenRestart_ShouldStartNewSession()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        panel.ViewportChanged(80, 24);
        await panel.Starting;
        var first = _launcher.Started[0];

        // Act
        first.Exit(130);
        var notice = panel.Notice;
        await panel.RestartAsync();

        // Assert
        notice.ShouldBe("O shell terminou (código 130).");
        first.IsDisposed.ShouldBeTrue();
        _launcher.Started.Count.ShouldBe(2);
        panel.Session.ShouldBeSameAs(_launcher.Started[1]);
        panel.Notice.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve mostrar o erro quando o shell não abrir")]
    [Trait("Category", "Failed")]
    public async Task Start_LauncherFails_ShouldShowNotice()
    {
        // Arrange
        _launcher.Failure = Error.Unavailable("Não foi possível abrir o shell /bin/nada", "terminal_spawn_failed");
        var panel = CreatePanel();

        // Act
        panel.Show();
        panel.ViewportChanged(80, 24);
        await panel.Starting;

        // Assert
        panel.Session.ShouldBeNull();
        panel.Notice.ShouldBe("Não foi possível abrir o shell /bin/nada");
    }

    [Fact(DisplayName = "Deve mandar o teclado ao shell e apagar a seleção")]
    [Trait("Category", "Success")]
    public async Task Send_ShouldWriteAndClearSelection()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        panel.ViewportChanged(80, 24);
        await panel.Starting;
        panel.Selection = (new TerminalPosition(0, 0), new TerminalPosition(0, 3));

        // Act
        panel.Send("ls\r"u8);

        // Assert
        _launcher.Started[0].Written.ShouldBe("ls\r");
        panel.HasSelection.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve copiar a seleção e colar com bracketed paste quando o programa pedir")]
    [Trait("Category", "Success")]
    public async Task CopyAndPaste_ShouldUseClipboard()
    {
        // Arrange
        var clipboard = new FakeClipboard();
        var panel = CreatePanel();
        panel.Show();
        panel.ViewportChanged(20, 5);
        await panel.Starting;
        var session = _launcher.Started[0];
        session.Output("primeira\r\nsegunda\e[?2004h");
        panel.Selection = (new TerminalPosition(0, 2), new TerminalPosition(1, 2));

        // Act
        await panel.CopyAsync(clipboard);
        var copied = clipboard.Text;
        clipboard.Text = "echo oi\n";
        await panel.PasteAsync(clipboard);

        // Assert
        copied.ShouldBe("imeira\nseg");
        session.Written.ShouldBe("\e[200~echo oi\r\e[201~");
    }

    [Fact(DisplayName = "Deve fechar o shell e liberar a sessão ao fechar o painel")]
    [Trait("Category", "Success")]
    public async Task CloseAsync_ShouldDisposeSession()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        panel.ViewportChanged(80, 24);
        await panel.Starting;

        // Act
        await panel.CloseAsync();

        // Assert
        _launcher.Started[0].IsDisposed.ShouldBeTrue();
        panel.Session.ShouldBeNull();
        panel.Title.ShouldBe("Terminal");
    }

    [Fact(DisplayName = "Deve abrir o terminal no lugar de Problemas pelo comando e fechar o shell junto com a solução")]
    [Trait("Category", "Success")]
    public async Task ToggleTerminal_ThenCloseSolution_ShouldStartAndKillShell()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleTerminal);
        viewModel.Terminal.Active!.ViewportChanged(90, 25);
        await viewModel.Terminal.Active!.Starting;
        var opened = (viewModel.ToolWindows.IsTerminalVisible, viewModel.ToolWindows.IsProblemsVisible);
        var active = viewModel.SideBarBottom.Single(item => item.CommandId == CommandIds.ViewToggleTerminal).IsActive;
        await viewModel.CloseSolutionAsync();

        // Assert
        opened.ShouldBe((true, false));
        active.ShouldBeTrue();
        var session = _shell.Terminals.Started.ShouldHaveSingleItem();
        session.Options.WorkingDirectory.ShouldBe(_shell.Root);
        session.IsDisposed.ShouldBeTrue();
        viewModel.ToolWindows.IsTerminalVisible.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve copiar pelo comando só quando houver seleção no terminal")]
    [Trait("Category", "Success")]
    public async Task CopyCommand_ShouldRequireSelection()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleTerminal);
        viewModel.Terminal.Active!.ViewportChanged(40, 5);
        await viewModel.Terminal.Active!.Starting;
        _shell.Terminals.Started[0].Output("dotnet build");

        // Act
        var withoutSelection = _shell.Commands.CanExecute(CommandIds.TerminalCopy);
        viewModel.Terminal.Active!.Selection = (new TerminalPosition(0, 0), new TerminalPosition(0, 5));
        await _shell.Commands.ExecuteAsync(CommandIds.TerminalCopy);

        // Assert
        withoutSelection.ShouldBeFalse();
        _shell.Clipboard.Text.ShouldBe("dotnet");
    }

    public async ValueTask DisposeAsync() => await _shell.DisposeAsync();

    internal sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void Post(Action action) => action();
    }
}