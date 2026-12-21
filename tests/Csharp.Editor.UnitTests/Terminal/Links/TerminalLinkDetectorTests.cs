using System.Text;

using Csharp.Editor.Terminal.Emulation;
using Csharp.Editor.Terminal.Links;

namespace Csharp.Editor.UnitTests.Terminal.Links;

/// <summary>Links na saída do terminal (Fase 1C, E5).</summary>
public sealed class TerminalLinkDetectorTests
{
    [Theory(DisplayName = "Deve reconhecer arquivos no formato do compilador e caminho:linha:coluna")]
    [Trait("Category", "Success")]
    [InlineData("Program.cs(12,5): error CS1002: ; expected", "Program.cs", 12, 5)]
    [InlineData("/work/src/App/Order.cs(3,10,3,14): warning CS0168", "/work/src/App/Order.cs", 3, 10)]
    [InlineData(@"C:\src\App\Program.cs(7): error", @"C:\src\App\Program.cs", 7, null)]
    [InlineData("src/app.ts:42:7 - error TS2304", "src/app.ts", 42, 7)]
    [InlineData("  at Main() in ./Program.cs:12", "./Program.cs", 12, null)]
    public void Detect_FileFormats_ShouldReturnPathLineAndColumn(string text, string path, int line, int? column)
    {
        // Act
        var link = TerminalLinkDetector.Detect(text).ShouldHaveSingleItem();

        // Assert
        link.Kind.ShouldBe(TerminalLinkKind.File);
        link.Target.ShouldBe(path);
        link.Line.ShouldBe(line);
        link.Column.ShouldBe(column);
    }

    [Theory(DisplayName = "Deve reconhecer URLs sem a pontuação do fim da frase")]
    [Trait("Category", "Success")]
    [InlineData("veja https://learn.microsoft.com/dotnet/core.", "https://learn.microsoft.com/dotnet/core")]
    [InlineData("Now listening on: http://localhost:5000", "http://localhost:5000")]
    [InlineData("(docs em https://example.com/a_(b))", "https://example.com/a_(b)")]
    public void Detect_Urls_ShouldTrimTrailingPunctuation(string text, string url)
    {
        // Act
        var link = TerminalLinkDetector.Detect(text).ShouldHaveSingleItem();

        // Assert
        link.Kind.ShouldBe(TerminalLinkKind.Url);
        link.Target.ShouldBe(url);
    }

    [Theory(DisplayName = "Não deve ver link em horários, versões e endereços sem arquivo")]
    [Trait("Category", "Failed")]
    [InlineData("Time Elapsed 00:00:01.23")]
    [InlineData("listening on 127.0.0.1:5000")]
    [InlineData("Restored in 1.2s (12:30)")]
    [InlineData("hello world")]
    public void Detect_PlainText_ShouldFindNothing(string text)
    {
        // Act & Assert
        TerminalLinkDetector.Detect(text).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve achar o link que passa da largura e continua na linha de baixo")]
    [Trait("Category", "Success")]
    public void At_WrappedLink_ShouldSpanBothRows()
    {
        // Arrange
        var terminal = new TerminalEmulator(20, 5);
        terminal.Feed(Encoding.UTF8.GetBytes("erro: src/Program.cs(12,5)\r\n"));
        var line = terminal.GetLogicalLine(terminal.ScrollbackCount + 1);

        // Act
        var link = TerminalLinkDetector.At(line, new TerminalPosition(terminal.ScrollbackCount + 1, 2)).ShouldNotBeNull();

        // Assert
        line.Text.ShouldStartWith("erro: src/Program.cs(12,5)");
        link.Target.ShouldBe("src/Program.cs");
        link.Start.ShouldBe(new TerminalPosition(terminal.ScrollbackCount, 6));
        link.End.ShouldBe(new TerminalPosition(terminal.ScrollbackCount + 1, 5));
    }

    [Fact(DisplayName = "Não deve achar link numa célula fora dele")]
    [Trait("Category", "Failed")]
    public void At_OutsideLink_ShouldReturnNull()
    {
        // Arrange
        var terminal = new TerminalEmulator(80, 5);
        terminal.Feed(Encoding.UTF8.GetBytes("erro em Program.cs(1,2) agora"));

        // Act
        var link = TerminalLinkDetector.At(terminal.GetLogicalLine(0), new TerminalPosition(0, 2));

        // Assert
        link.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve achar o erro na saída gravada de um dotnet build real")]
    [Trait("Category", "Success")]
    public void Detect_DotnetBuildRecording_ShouldFindCompilerError()
    {
        // Arrange
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Terminal", "Emulation", "Recordings", "dotnet-build.rec"));
        var terminal = new TerminalEmulator(100, 30);
        terminal.Feed(bytes);

        // Act
        var links = Enumerable.Range(0, terminal.LineCount)
            .Select(index => terminal.GetLogicalLine(index).Text)
            .Distinct()
            .SelectMany(TerminalLinkDetector.Detect)
            .ToList();

        // Assert
        links.ShouldContain(link => link.Kind == TerminalLinkKind.File && link.Target == "/work/bproj/C.cs" && link.Line == 1 && link.Column == 30);
    }
}