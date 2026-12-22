using Csharp.Editor.Terminal.Sessions;

namespace Csharp.Editor.IntegrationTests.Terminal;

/// <summary>Shell real num PTY (<c>Porta.Pty</c>), no macOS e no Linux.</summary>
public sealed class PtyTerminalSessionTests
{
    private static async Task<string> WaitForScreenAsync(ITerminalSession session, Func<string, bool> condition, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            string screen;
            lock (session.SyncRoot)
                screen = session.Emulator.GetScreenText();

            if (condition(screen))
                return screen;

            await Task.Delay(50, timeout.Token);
        }
    }

    [Fact(DisplayName = "Deve rodar o comando no shell real, com o tamanho e a pasta pedidos, e responder ao teclado")]
    [Trait("Category", "Success")]
    public async Task Start_RealShell_ShouldRunCommandsWithRequestedSize()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "No Windows o shell é PowerShell; este roteiro usa sh.");

        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var directory = Directory.CreateTempSubdirectory("pty-").FullName;
        var started = await new PtyTerminalLauncher().StartAsync(
            new TerminalStartOptions { WorkingDirectory = directory, Columns = 70, Rows = 12, Shell = "/bin/sh", Arguments = [] },
            cancellationToken);
        await using var session = started.Value.ShouldNotBeNull();

        // Act
        session.Write("stty size; pwd; printf '\\033[31mvermelho\\033[0m\\n'\r"u8);
        var screen = await WaitForScreenAsync(session, text => text.Contains("vermelho", StringComparison.Ordinal) && text.Contains("12 70", StringComparison.Ordinal), cancellationToken);
        session.Resize(50, 10);
        session.Write("stty size\r"u8);
        var resized = await WaitForScreenAsync(session, text => text.Contains("10 50", StringComparison.Ordinal), cancellationToken);

        // Assert
        screen.ShouldContain(Path.GetFileName(directory));
        resized.ShouldContain("10 50");
    }

    [Fact(DisplayName = "Deve avisar a saída do shell com o código e matar os processos filhos ao fechar")]
    [Trait("Category", "Success")]
    public async Task Exit_AndDispose_ShouldReportCodeAndKillChildren()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Roteiro em sh.");

        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var exited = new TaskCompletionSource<int?>();
        var launcher = new PtyTerminalLauncher();
        var options = new TerminalStartOptions { WorkingDirectory = Path.GetTempPath(), Columns = 40, Rows = 5, Shell = "/bin/sh", Arguments = ["-c", "exit 7"] };
        var quick = (await launcher.StartAsync(options, cancellationToken)).Value.ShouldNotBeNull();
        quick.Exited += code => exited.TrySetResult(code);
        var marker = $"sleep {Random.Shared.Next(200, 900)}";
        var busy = (await launcher.StartAsync(options with { Arguments = ["-c", $"{marker} & {marker}"] }, cancellationToken)).Value.ShouldNotBeNull();
        await Task.Delay(500, cancellationToken);

        // Act
        var code = await exited.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await busy.DisposeAsync();
        await quick.DisposeAsync();
        await Task.Delay(300, cancellationToken);
        using var pgrep = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("pgrep", ["-f", marker]) { RedirectStandardOutput = true })!;
        var remaining = await pgrep.StandardOutput.ReadToEndAsync(cancellationToken);
        await pgrep.WaitForExitAsync(cancellationToken);

        // Assert
        code.ShouldBe(7);
        busy.HasExited.ShouldBeTrue();
        remaining.Trim().ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve avisar a saída com o código para quem assina depois que o shell já saiu")]
    [Trait("Category", "Success")]
    public async Task Exited_SubscribedAfterExit_ShouldStillReportCode()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Roteiro em sh.");

        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var options = new TerminalStartOptions { WorkingDirectory = Path.GetTempPath(), Columns = 40, Rows = 5, Shell = "/bin/sh", Arguments = ["-c", "exit 3"] };
        await using var session = (await new PtyTerminalLauncher().StartAsync(options, cancellationToken)).Value.ShouldNotBeNull();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!session.HasExited && DateTime.UtcNow < deadline)
            await Task.Delay(20, cancellationToken);

        int? reported = null;
        var calls = 0;

        // Act
        session.Exited += code =>
        {
            reported = code;
            calls++;
        };

        // Assert
        session.HasExited.ShouldBeTrue();
        (calls, reported).ShouldBe((1, (int?)3));
    }
}