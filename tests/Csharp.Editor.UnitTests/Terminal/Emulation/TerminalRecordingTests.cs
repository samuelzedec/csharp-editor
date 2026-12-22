using System.Diagnostics;

using Csharp.Editor.Terminal.Emulation;

namespace Csharp.Editor.UnitTests.Terminal.Emulation;

/// <summary>
/// Saídas reais capturadas por um PTY (macOS, <c>TERM=xterm-256color</c>), com caminhos e nome da
/// máquina trocados por <c>/work</c> e <c>host</c>.
/// </summary>
public sealed class TerminalRecordingTests
{
    private static byte[] Recording(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Terminal", "Emulation", "Recordings", name));

    private static TerminalEmulator Play(byte[] bytes, int columns, int rows)
    {
        var terminal = new TerminalEmulator(columns, rows);
        terminal.Feed(bytes);
        return terminal;
    }

    /// <summary>Reproduz até o programa sair da tela alternativa (<c>ESC[?1049l</c>).</summary>
    private static TerminalEmulator PlayUntilAlternateScreenExit(string name, int columns, int rows)
    {
        var bytes = Recording(name);
        var end = bytes.AsSpan().IndexOf("\e[?1049l"u8);
        end.ShouldBeGreaterThan(0);
        return Play(bytes[..end], columns, rows);
    }

    private static string Row(TerminalEmulator terminal, int row) => terminal.GetViewportLine(row).ToText();

    [Fact(DisplayName = "Deve quebrar o comando longo do zsh na mesma coluna que o terminal real")]
    [Trait("Category", "Success")]
    public void Play_ZshLongLine_ShouldWrapLikeRealTerminal()
    {
        // Act
        var terminal = Play(Recording("zsh-long-line.rec"), 40, 10);

        // Assert
        Row(terminal, 1).ShouldBe("$ echo 012345678901234567890123456789012");
        Row(terminal, 2).ShouldBe("3456789ABCDEFGHIJ");
        Row(terminal, 3).ShouldBe("0123456789012345678901234567890123456789");
        Row(terminal, 4).ShouldBe("ABCDEFGHIJ");
        Row(terminal, 5).ShouldBe("$ exit");
    }

    [Fact(DisplayName = "Deve mostrar o arquivo e os tils (~) do vim na tela alternativa")]
    [Trait("Category", "Success")]
    public void Play_VimOpen_ShouldDrawBufferOnAlternateScreen()
    {
        // Act
        var terminal = PlayUntilAlternateScreenExit("vim-open-quit.rec", 80, 24);

        // Assert
        terminal.IsAlternateScreen.ShouldBeTrue();
        Row(terminal, 0).ShouldBe("linha 1");
        Row(terminal, 1).ShouldBe("linha 2 com texto");
        Row(terminal, 2).ShouldBe("linha 3");
        Row(terminal, 3).ShouldBe("~");
        terminal.GetViewportLine(3)[0].Foreground.ShouldBe(TerminalColor.Indexed(12));
        Row(terminal, 22).ShouldBe("~");
    }

    [Fact(DisplayName = "Deve voltar ao shell depois do vim com a quebra de linha funcionando")]
    [Trait("Category", "Success")]
    public void Play_AfterVim_ShouldRestoreShellAndWrapLongLines()
    {
        // Act
        var terminal = Play(Recording("vim-open-quit.rec"), 80, 24);

        // Assert
        terminal.IsAlternateScreen.ShouldBeFalse();
        terminal.AutoWrap.ShouldBeTrue();
        Row(terminal, 1).ShouldBe("$ vim -u NONE -N arq.txt");
        Row(terminal, 4).ShouldBe("depois-do-vim-012345678901234567890123456789012345678901234567890123456789012345");
        Row(terminal, 5).ShouldBe("6789XYZ");
        Row(terminal, 6).ShouldBe("$ exit");
    }

    [Fact(DisplayName = "Deve paginar no less e devolver o shell intacto ao sair")]
    [Trait("Category", "Success")]
    public void Play_Less_ShouldPageAndRestoreShell()
    {
        // Arrange
        var bytes = Recording("less-page.rec");

        // Act
        var paging = PlayUntilAlternateScreenExit("less-page.rec", 80, 24);
        var after = Play(bytes, 80, 24);

        // Assert
        Row(paging, 0).ShouldBe("24");
        Row(paging, 22).ShouldBe("46");
        Row(after, 1).ShouldBe("$ less nums.txt");
        Row(after, 2).ShouldBe("$ echo fim");
        Row(after, 3).ShouldBe("fim");
    }

    [Fact(DisplayName = "Deve desenhar o cabeçalho e a tabela do top")]
    [Trait("Category", "Success")]
    public void Play_Top_ShouldDrawHeaderAndTable()
    {
        // Act
        var terminal = PlayUntilAlternateScreenExit("top.rec", 100, 30);

        // Assert
        Row(terminal, 0).ShouldStartWith("Processes:");
        Row(terminal, 9).ShouldStartWith("PID");
        Row(terminal, 9).ShouldEndWith("COMMAND");
        Row(terminal, 10).ShouldEndWith("zsh");
    }

    [Fact(DisplayName = "Deve mostrar o erro do dotnet build em vermelho e com o caminho inteiro")]
    [Trait("Category", "Success")]
    public void Play_DotnetBuild_ShouldShowColoredError()
    {
        // Act
        var terminal = Play(Recording("dotnet-build.rec"), 100, 30);

        // Assert
        var error = terminal.GetViewportLine(4);
        error.ToText().ShouldStartWith("/work/bproj/C.cs(1,30): error CS0029:");
        error[0].Foreground.ShouldBe(TerminalColor.Indexed(1));
        error[0].Style.ShouldBe(CellStyle.Bold);
        error.IsWrapped.ShouldBeTrue();
        Row(terminal, 7).ShouldBe("Build FAILED.");
    }

    [Fact(DisplayName = "Deve processar 1,5 MB de saída (seq 1 200000) em bem menos de um segundo")]
    [Trait("Category", "Success")]
    public void Feed_LargeOutput_ShouldBeFast()
    {
        // Arrange
        var bytes = System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Range(1, 200_000).Select(n => $"{n}\r\n")));

        // Act
        // Mede três vezes e fica com a melhor: o limite vale para o código, não para a carga da máquina
        // quando a suíte inteira roda em paralelo.
        var runs = Enumerable.Range(0, 3).Select(_ => FeedInChunks(bytes)).ToList();

        // Assert
        runs.ShouldAllBe(run => run.LastLine == "200000");
        runs.Min(run => run.Elapsed).TotalMilliseconds.ShouldBeLessThan(500);
    }

    private static (string LastLine, TimeSpan Elapsed) FeedInChunks(byte[] bytes)
    {
        var terminal = new TerminalEmulator(120, 40);
        terminal.Feed(bytes.AsSpan(0, 1000));

        var stopwatch = Stopwatch.StartNew();
        for (var offset = 1000; offset < bytes.Length; offset += 4096)
            terminal.Feed(bytes.AsSpan(offset, Math.Min(4096, bytes.Length - offset)));

        stopwatch.Stop();
        return (terminal.GetViewportLine(terminal.Rows - 2).ToText(), stopwatch.Elapsed);
    }
}