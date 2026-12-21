using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.UnitTests.App.Features.Shell;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Terminal;

/// <summary>Abas e divisões do terminal (Fase 1C, E4).</summary>
public sealed class TerminalTabsTests : IAsyncDisposable
{
    private readonly ShellHarness _shell = new();
    private readonly FakeTerminalLauncher _launcher = new();

    private TerminalPanelViewModel CreatePanel() =>
        new(_launcher, new TerminalInstanceTests.ImmediateDispatcher(), NullLogger<TerminalPanelViewModel>.Instance) { WorkingDirectory = _shell.Root };

    private static async Task StartAsync(TerminalInstanceViewModel instance, int columns = 80, int rows = 24)
    {
        instance.ViewportChanged(columns, rows);
        await instance.Starting;
    }

    [Fact(DisplayName = "Deve rodar duas abas e uma divisão ao mesmo tempo e fechar só o shell do terminal focado")]
    [Trait("Category", "Success")]
    public async Task TabsAndSplit_CloseActive_ShouldKillOnlyItsShell()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        await StartAsync(panel.Active!);
        var second = panel.NewTab();
        await StartAsync(second);
        var split = panel.Split().ShouldNotBeNull();
        await StartAsync(split, 40);

        // Act
        var running = _launcher.Started.Count(session => !session.IsDisposed);
        await panel.CloseActiveAsync();

        // Assert
        running.ShouldBe(3);
        _launcher.Started.Select(session => session.IsDisposed).ShouldBe([false, false, true]);
        panel.Tabs.Count.ShouldBe(2);
        panel.ActiveTab!.Panes.ShouldHaveSingleItem().ShouldBeSameAs(second);
        panel.Active.ShouldBeSameAs(second);
    }

    [Fact(DisplayName = "Deve dividir só uma vez por aba")]
    [Trait("Category", "Failed")]
    public void Split_Twice_ShouldKeepTwoPanes()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();

        // Act
        var first = panel.Split();
        var second = panel.Split();

        // Assert
        first.ShouldNotBeNull();
        second.ShouldBeNull();
        panel.CanSplit.ShouldBeFalse();
        panel.ActiveTab!.Panes.Count.ShouldBe(2);
    }

    [Fact(DisplayName = "Deve fechar só um terminal da divisão pelo × e manter o outro na aba")]
    [Trait("Category", "Success")]
    public async Task CloseAsync_SplitPane_ShouldKeepTheOther()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        var left = panel.Active!;
        var tab = panel.ActiveTab!;
        await StartAsync(left);
        var right = panel.Split()!;
        await StartAsync(right, 40);
        panel.NewTab();

        // Act
        await panel.CloseAsync(right);

        // Assert
        _launcher.Started.Select(session => session.IsDisposed).ShouldBe([false, true]);
        panel.Tabs.Count.ShouldBe(2);
        tab.Panes.ShouldHaveSingleItem().ShouldBeSameAs(left);
        tab.IsSplit.ShouldBeFalse();
        tab.CanSplit.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve passar para a aba vizinha ao fechar o único terminal da aba ativa")]
    [Trait("Category", "Success")]
    public async Task CloseAsync_LastPaneOfActiveTab_ShouldActivateNeighbor()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        var first = panel.Active!;
        var other = panel.NewTab();

        // Act
        panel.ActivatePane(first);
        await panel.CloseAsync(first);

        // Assert
        panel.Tabs.ShouldHaveSingleItem().Panes.ShouldHaveSingleItem().ShouldBeSameAs(other);
        panel.Active.ShouldBeSameAs(other);
        other.IsActive.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve avisar que o painel ficou vazio ao fechar o último terminal")]
    [Trait("Category", "Success")]
    public async Task CloseActiveAsync_LastTerminal_ShouldRaiseEmptied()
    {
        // Arrange
        var panel = CreatePanel();
        var emptied = false;
        panel.Emptied += () => emptied = true;
        panel.Show();

        // Act
        await panel.CloseActiveAsync();

        // Assert
        emptied.ShouldBeTrue();
        panel.Tabs.ShouldBeEmpty();
        panel.Active.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve tornar ativo o terminal que ganhou o foco, mesmo em outra aba")]
    [Trait("Category", "Success")]
    public void NotifyFocused_ShouldActivatePane()
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        var left = panel.Active!;
        var firstTab = panel.ActiveTab!;
        panel.Split();
        panel.NewTab();

        // Act
        left.NotifyFocused();

        // Assert
        panel.ActiveTab.ShouldBeSameAs(firstTab);
        panel.Active.ShouldBeSameAs(left);
        firstTab.IsActive.ShouldBeTrue();
        firstTab.Panes.Select(pane => pane.IsActive).ShouldBe([true, false]);
    }

    [Theory(DisplayName = "Deve renomear o terminal focado e voltar ao título do shell com nome vazio")]
    [Trait("Category", "Success")]
    [InlineData("build", "build")]
    [InlineData("   ", "zsh")]
    public async Task Rename_ShouldSetCustomTitle(string typed, string expected)
    {
        // Arrange
        var panel = CreatePanel();
        panel.Show();
        await StartAsync(panel.Active!);
        var right = panel.Split()!;
        await StartAsync(right);
        TerminalInstanceViewModel? started = null;
        panel.RenameStarted += instance => started = instance;

        // Act
        panel.BeginRename();
        var renaming = (right.IsRenaming, right.RenameText, panel.Renaming);
        right.RenameText = typed;
        right.ConfirmRename();

        // Assert
        renaming.ShouldBe((true, "zsh", right));
        started.ShouldBeSameAs(right);
        right.IsRenaming.ShouldBeFalse();
        right.DisplayTitle.ShouldBe(expected);
        panel.ActiveTab!.Panes[0].DisplayTitle.ShouldBe("zsh");
    }

    [Fact(DisplayName = "Deve criar, dividir, renomear e fechar pelos comandos e esconder o painel no fim")]
    [Trait("Category", "Success")]
    public async Task Commands_ShouldDriveTabsAndHidePanelWhenEmpty()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var commands = _shell.Commands;

        // Act
        await commands.ExecuteAsync(CommandIds.TerminalNew);
        var afterFirst = (viewModel.ToolWindows.IsTerminalVisible, viewModel.Terminal.Tabs.Count);
        await commands.ExecuteAsync(CommandIds.TerminalNew);
        await commands.ExecuteAsync(CommandIds.TerminalSplit);
        var canSplitAgain = commands.CanExecute(CommandIds.TerminalSplit);
        await commands.ExecuteAsync(CommandIds.TerminalRename);
        viewModel.Terminal.Active!.RenameText = "testes";
        await commands.ExecuteAsync(CommandIds.TerminalRenameConfirm);
        var renamed = viewModel.Terminal.Active.DisplayTitle;
        var splitTab = viewModel.Terminal.ActiveTab!;
        await commands.ExecuteAsync(CommandIds.TerminalClose, splitTab.Panes[1]);
        var afterClosingOne = (viewModel.Terminal.Tabs.Count, splitTab.Panes.Count);
        await commands.ExecuteAsync(CommandIds.TerminalSelect, viewModel.Terminal.Tabs[0].Panes[0]);
        await commands.ExecuteAsync(CommandIds.TerminalClose);
        await commands.ExecuteAsync(CommandIds.TerminalClose, splitTab.Panes[0]);

        // Assert
        afterFirst.ShouldBe((true, 1));
        canSplitAgain.ShouldBeFalse();
        renamed.ShouldBe("testes");
        afterClosingOne.ShouldBe((2, 1));
        viewModel.Terminal.Tabs.ShouldBeEmpty();
        viewModel.ToolWindows.IsTerminalVisible.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve habilitar o botão de dividir assim que o terminal abrir e desabilitar depois de dividir")]
    [Trait("Category", "Success")]
    public async Task SplitButton_ShouldFollowPanelState()
    {
        // Arrange
        var viewModel = _shell.CreateViewModel();
        viewModel.InitialPath = _shell.Solution;
        await viewModel.InitializeAsync();
        var split = viewModel.Terminal.SplitCommand.ShouldNotBeNull();
        var notifications = 0;
        split.CanExecuteChanged += (_, _) => notifications++;
        var beforeOpen = split.CanExecute(null);

        // Act
        await _shell.Commands.ExecuteAsync(CommandIds.ViewToggleTerminal);
        var afterOpenNotifications = notifications;
        var afterOpen = split.CanExecute(null);
        await _shell.Commands.ExecuteAsync(CommandIds.TerminalSplit);

        // Assert
        beforeOpen.ShouldBeFalse();
        afterOpenNotifications.ShouldBeGreaterThan(0);
        afterOpen.ShouldBeTrue();
        split.CanExecute(null).ShouldBeFalse();
        notifications.ShouldBeGreaterThan(afterOpenNotifications);
    }

    public async ValueTask DisposeAsync() => await _shell.DisposeAsync();
}