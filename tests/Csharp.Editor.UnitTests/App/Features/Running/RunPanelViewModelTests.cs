using Csharp.Editor.App.Features.Running;
using Csharp.Editor.Core.Running;
using Csharp.Editor.UnitTests.App.Features.Shell;
using Csharp.Editor.UnitTests.App.Features.Terminal;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Running;

public sealed class RunPanelViewModelTests
{
    private readonly FakeTerminalLauncher _launcher = new();

    private static readonly RunnableProject Console = new("Hello.Console", "/s/src/Hello.Console/Hello.Console.csproj", ["net11.0"], IsWeb: false, []);

    private static readonly RunnableProject Web = new(
        "Hello.Web",
        "/s/src/Hello.Web/Hello.Web.csproj",
        ["net11.0"],
        IsWeb: true,
        [new LaunchProfile("http", null, new Dictionary<string, string>(), "http://localhost:5180")]);

    private RunPanelViewModel CreatePanel() =>
        new(_launcher, new ShellHarness.InlineDispatcher(), NullLogger<RunPanelViewModel>.Instance) { Dotnet = () => "/sdk/dotnet" };

    /// <summary>A view mediu o painel: só então o processo abre (como no terminal).</summary>
    private static async Task LayOutAsync(RunTabViewModel tab)
    {
        tab.Terminal.ViewportChanged(100, 30);
        await tab.Terminal.Starting;
    }

    [Fact(DisplayName = "Deve abrir o dotnet run da configuração numa aba nova, na pasta do projeto")]
    [Trait("Category", "Success")]
    public async Task StartAsync_NewConfiguration_ShouldOpenTabAndRunDotnet()
    {
        // Arrange
        var panel = CreatePanel();

        // Act
        var tab = await panel.StartAsync(new RunConfiguration(Web, "net11.0", Web.Profiles[0]));
        await LayOutAsync(tab);

        // Assert
        panel.Tabs.ShouldHaveSingleItem().ShouldBeSameAs(tab);
        panel.ActiveTab.ShouldBeSameAs(tab);
        tab.Title.ShouldBe("Hello.Web: http");
        tab.IsRunning.ShouldBeTrue();
        panel.CanStop.ShouldBeTrue();
        var options = _launcher.Started.ShouldHaveSingleItem().Options;
        options.Shell.ShouldBe("/sdk/dotnet");
        options.Arguments.ShouldBe(["run", "--project", Web.ProjectPath, "--no-build", "--framework", "net11.0", "--launch-profile", "http"]);
        tab.Terminal.WorkingDirectory.ShouldBe("/s/src/Hello.Web");
        options.Environment.ShouldNotBeNull()["DOTNET_NOLOGO"].ShouldBe("1");
    }

    [Fact(DisplayName = "Deve marcar a aba como parada quando o processo sai e avisar o código")]
    [Trait("Category", "Success")]
    public async Task ProcessExit_ShouldStopTab()
    {
        // Arrange
        var panel = CreatePanel();
        var changes = 0;
        panel.RunningChanged += () => changes++;
        var tab = await panel.StartAsync(new RunConfiguration(Console, "net11.0", null));
        await LayOutAsync(tab);

        // Act
        _launcher.Started[0].Exit(3);

        // Assert
        tab.IsRunning.ShouldBeFalse();
        panel.CanStop.ShouldBeFalse();
        panel.CanRerun.ShouldBeTrue();
        tab.Terminal.Notice.ShouldBe("O processo terminou (código 3).");
        tab.Terminal.RestartLabel.ShouldBe("Executar de novo");
        changes.ShouldBe(2);
    }

    [Fact(DisplayName = "Deve encerrar o processo ao parar e manter a aba com a saída")]
    [Trait("Category", "Success")]
    public async Task StopAsync_Running_ShouldTerminateAndKeepTab()
    {
        // Arrange
        var panel = CreatePanel();
        var tab = await panel.StartAsync(new RunConfiguration(Console, "net11.0", null));
        await LayOutAsync(tab);
        _launcher.Started[0].Output("Olá, mundo");

        // Act
        await panel.StopAsync();

        // Assert
        _launcher.Started[0].Terminations.ShouldBe(1);
        _launcher.Started[0].IsDisposed.ShouldBeFalse();
        tab.IsRunning.ShouldBeFalse();
        panel.Tabs.ShouldHaveSingleItem();
    }

    [Fact(DisplayName = "Deve reaproveitar a aba ao executar de novo a mesma configuração, com um processo novo")]
    [Trait("Category", "Success")]
    public async Task RerunAsync_SameConfiguration_ShouldReuseTab()
    {
        // Arrange
        var panel = CreatePanel();
        var tab = await panel.StartAsync(new RunConfiguration(Console, "net11.0", null));
        await LayOutAsync(tab);

        // Act
        await panel.RerunAsync();

        // Assert
        panel.Tabs.ShouldHaveSingleItem().ShouldBeSameAs(tab);
        _launcher.Started.Count.ShouldBe(2);
        _launcher.Started[0].IsDisposed.ShouldBeTrue();
        tab.IsRunning.ShouldBeTrue();
        tab.Terminal.Notice.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve abrir outra aba para outra configuração e fechar encerrando o processo")]
    [Trait("Category", "Success")]
    public async Task CloseAsync_ShouldDisposeProcessAndActivateNext()
    {
        // Arrange
        var panel = CreatePanel();
        var emptied = 0;
        panel.Emptied += () => emptied++;
        var console = await panel.StartAsync(new RunConfiguration(Console, "net11.0", null));
        await LayOutAsync(console);
        var web = await panel.StartAsync(new RunConfiguration(Web, "net11.0", Web.Profiles[0]));
        await LayOutAsync(web);

        // Act
        await panel.CloseAsync(web);
        var activeAfterFirst = panel.ActiveTab;
        await panel.CloseAsync(console);

        // Assert
        activeAfterFirst.ShouldBeSameAs(console);
        _launcher.Started.ShouldAllBe(session => session.IsDisposed);
        panel.Tabs.ShouldBeEmpty();
        panel.IsAnyRunning.ShouldBeFalse();
        emptied.ShouldBe(1);
    }

    [Fact(DisplayName = "Deve parar a aba quando o dotnet não abre no PTY")]
    [Trait("Category", "Failed")]
    public async Task StartAsync_LaunchFails_ShouldNotStayRunning()
    {
        // Arrange
        var panel = CreatePanel();
        _launcher.Failure = Csharp.Editor.Core.Common.Error.Unavailable("Não foi possível abrir o shell /sdk/dotnet.", "terminal_spawn_failed");

        // Act
        var tab = await panel.StartAsync(new RunConfiguration(Console, "net11.0", null));
        await LayOutAsync(tab);

        // Assert
        tab.IsRunning.ShouldBeFalse();
        tab.Terminal.Notice.ShouldNotBeNull();
    }
}