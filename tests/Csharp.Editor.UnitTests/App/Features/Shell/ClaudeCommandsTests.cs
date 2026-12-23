using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.Core.Common;
using Csharp.Editor.Core.Diagnostics;
using Csharp.Editor.Core.Text;

using NSubstitute;

namespace Csharp.Editor.UnitTests.App.Features.Shell;

public sealed class ClaudeCommandsTests
{
    [Fact(DisplayName = "Deve liberar o painel só com solução aberta, e lembrar que ele ficou visível")]
    [Trait("Category", "Success")]
    public async Task Toggle_SolutionOpen_ShouldShowPanelAndRemember()
    {
        // Arrange
        await using var harness = new ShellHarness();
        var shell = harness.CreateViewModel();
        var toggle = harness.Commands.Command(CommandIds.ClaudeToggle);
        var beforeOpen = toggle.CanExecute(null);
        await shell.OpenAsync(harness.Solution);

        // Act
        toggle.Execute(null);

        // Assert
        beforeOpen.ShouldBeFalse();
        shell.ToolWindows.IsClaudeVisible.ShouldBeTrue();
        shell.Claude.SolutionName.ShouldNotBeNull();
    }

    [Fact(DisplayName = "Deve esconder o painel pelo botão de fechar")]
    [Trait("Category", "Success")]
    public async Task Close_PanelVisible_ShouldHidePanel()
    {
        // Arrange
        await using var harness = new ShellHarness();
        var shell = harness.CreateViewModel();
        await shell.OpenAsync(harness.Solution);
        await harness.Commands.ExecuteAsync(CommandIds.ClaudeToggle);
        var visibleBefore = shell.ToolWindows.IsClaudeVisible;

        // Act
        shell.Claude.CloseCommand!.Execute(null);

        // Assert
        visibleBefore.ShouldBeTrue();
        shell.ToolWindows.IsClaudeVisible.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve abrir o Claude numa aba nova do terminal, digitando o comando uma vez só")]
    [Trait("Category", "Success")]
    public async Task OpenInTerminal_SolutionOpen_ShouldTypeClaudeOnce()
    {
        // Arrange
        await using var harness = new ShellHarness();
        var shell = harness.CreateViewModel();
        await shell.OpenAsync(harness.Solution);
        await harness.Commands.ExecuteAsync(CommandIds.ViewToggleTerminal);
        var first = shell.Terminal.Active!;

        // Act
        await harness.Commands.ExecuteAsync(CommandIds.ClaudeOpenInTerminal);
        var claude = shell.Terminal.Active!;
        first.ViewportChanged(80, 24);
        claude.ViewportChanged(80, 24);
        await Task.WhenAll(first.Starting, claude.Starting);
        await claude.RestartAsync();

        // Assert
        shell.ToolWindows.IsTerminalVisible.ShouldBeTrue();
        shell.Terminal.Tabs.Count.ShouldBe(2);
        claude.DisplayTitle.ShouldBe(ClaudeTerminalCommand.TabTitle);
        var (shellSession, claudeSession, restarted) = (harness.Terminals.Started[0], harness.Terminals.Started[1], harness.Terminals.Started[2]);
        shellSession.Written.ShouldBeEmpty();
        claudeSession.Written.ShouldContain("claude");
        claudeSession.Written.ShouldEndWith("\r");
        claudeSession.Options.WorkingDirectory.ShouldBe(harness.Root);
        restarted.Written.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve abrir o terminal com a aba do Claude quando o painel estava fechado")]
    [Trait("Category", "Success")]
    public async Task OpenInTerminal_PanelClosed_ShouldShowOnlyClaudeTab()
    {
        // Arrange
        await using var harness = new ShellHarness();
        var shell = harness.CreateViewModel();
        var available = harness.Commands.Command(CommandIds.ClaudeOpenInTerminal).CanExecute(null);
        await shell.OpenAsync(harness.Solution);

        // Act
        await harness.Commands.ExecuteAsync(CommandIds.ClaudeOpenInTerminal);

        // Assert
        available.ShouldBeFalse();
        shell.ToolWindows.IsTerminalVisible.ShouldBeTrue();
        shell.ToolWindows.IsProblemsVisible.ShouldBeFalse();
        shell.Terminal.Tabs.ShouldHaveSingleItem().Panes.ShouldHaveSingleItem().DisplayTitle.ShouldBe(ClaudeTerminalCommand.TabTitle);
    }

    [Fact(DisplayName = "Não deve aceitar nem rejeitar edição quando não há revisão aberta")]
    [Trait("Category", "Failed")]
    public async Task ReviewCommands_NoReview_ShouldBeUnavailable()
    {
        // Arrange
        await using var harness = new ShellHarness();
        _ = harness.CreateViewModel();

        // Act & Assert
        harness.Commands.Command(CommandIds.ClaudeAcceptEdit).CanExecute(null).ShouldBeFalse();
        harness.Commands.Command(CommandIds.ClaudeRejectEdit).CanExecute(null).ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve abrir o painel e pedir a correção do erro na linha do cursor")]
    [Trait("Category", "Success")]
    public async Task FixProblem_ErrorAtCaret_ShouldAskClaude()
    {
        // Arrange
        await using var harness = new ShellHarness();
        harness.ClaudeStates.Saved = ClaudeSolutionState.Empty with { IsTrusted = true };
        harness.Agent.StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        harness.Agent.SendAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        var shell = harness.CreateViewModel();
        await shell.OpenAsync(harness.Solution);
        var file = harness.CreateFile("Greeter.cs");
        var tab = (await shell.Editor.OpenAsync(file))!;
        tab.Diagnostics = [Problem(file, DiagnosticSeverity.Warning, "CS0168", 0), Problem(file, DiagnosticSeverity.Error, "CS0103", 14), Problem(file, DiagnosticSeverity.Hint, "IDE0001", 0)];
        shell.Claude.Active!.Input = "rascunho";

        // Act
        await harness.Commands.ExecuteAsync(CommandIds.ClaudeFixProblem);

        // Assert
        shell.ToolWindows.IsClaudeVisible.ShouldBeTrue();
        shell.Claude.Active!.Input.ShouldBe("rascunho");
        await harness.Agent.Received(1).SendAsync("Corrija o erro CS0103 em Greeter.cs:1: mensagem", Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve deixar o pedido de correção na caixa enquanto a pasta não é confiável")]
    [Trait("Category", "Failed")]
    public async Task FixProblem_UntrustedFolder_ShouldWaitInInput()
    {
        // Arrange
        await using var harness = new ShellHarness();
        var shell = harness.CreateViewModel();
        await shell.OpenAsync(harness.Solution);
        var problem = Problem(Path.Combine(harness.Root, "src", "A.cs"), DiagnosticSeverity.Warning, null, 0);

        // Act
        await harness.Commands.ExecuteAsync(CommandIds.ClaudeFixProblem, problem);

        // Assert
        shell.Claude.NeedsTrust.ShouldBeTrue();
        shell.Claude.Active!.Input.ShouldBe($"Corrija o aviso em {Path.Combine("src", "A.cs")}:1: mensagem");
        await harness.Agent.DidNotReceive().StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "Deve avisar quando não há problema na linha do cursor, sem abrir o painel")]
    [Trait("Category", "Failed")]
    public async Task FixProblem_CleanLine_ShouldOnlyNotify()
    {
        // Arrange
        await using var harness = new ShellHarness();
        var shell = harness.CreateViewModel();
        await shell.OpenAsync(harness.Solution);
        await shell.Editor.OpenAsync(harness.CreateFile("Program.cs"));

        // Act
        await harness.Commands.ExecuteAsync(CommandIds.ClaudeFixProblem);

        // Assert
        shell.Editor.Notice.ShouldBe("Nenhum erro ou aviso na linha do cursor.");
        shell.ToolWindows.IsClaudeVisible.ShouldBeFalse();
    }

    private static EditorDiagnostic Problem(string path, DiagnosticSeverity severity, string? code, int column) =>
        new(DocumentUri.FromFilePath(path), new TextRange(new TextPosition(0, column), new TextPosition(0, column + 1)), severity, "mensagem", code);

    [Fact(DisplayName = "Deve encerrar o processo do Claude ao sair da IDE")]
    [Trait("Category", "Success")]
    public async Task ShutdownAsync_ShouldDisposeSession()
    {
        // Arrange
        await using var harness = new ShellHarness();
        harness.ClaudeStates.Saved = ClaudeSolutionState.Empty with { IsTrusted = true };
        harness.Agent.StartAsync(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        harness.Agent.SendAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Result.Success());
        var shell = harness.CreateViewModel();
        await shell.OpenAsync(harness.Solution);
        shell.Claude.Active!.Input = "oi";
        await shell.Claude.SendAsync();

        // Act
        await shell.ShutdownAsync();

        // Assert
        await harness.Agent.Received(1).DisposeAsync();
    }

    [Theory(DisplayName = "Deve passar a dll ao host do .NET quando a IDE foi aberta com dotnet")]
    [Trait("Category", "Success")]
    [InlineData("/usr/local/bin/dotnet", new[] { "/usr/local/bin/dotnet", "/app/Csharp.Editor.App.dll", "--mcp-bridge" })]
    [InlineData("/app/Csharp.Editor.App", new[] { "/app/Csharp.Editor.App", "--mcp-bridge" })]
    public void BridgeCommand_Host_ShouldRunThisApp(string processPath, string[] expected) =>
        // Act & Assert
        Csharp.Editor.App.DependencyInjection.BridgeCommand(processPath, "/app").ShouldBe(expected);
}