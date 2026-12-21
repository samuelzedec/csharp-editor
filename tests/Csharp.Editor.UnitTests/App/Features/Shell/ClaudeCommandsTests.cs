using Csharp.Editor.App.Features.Claude;
using Csharp.Editor.App.Features.Commands;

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

    [Fact(DisplayName = "Deve encerrar o processo do Claude ao sair da IDE")]
    [Trait("Category", "Success")]
    public async Task ShutdownAsync_ShouldDisposeSession()
    {
        // Arrange
        await using var harness = new ShellHarness();
        var shell = harness.CreateViewModel();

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