using System.Text;

using Csharp.Editor.Terminal.Emulation;

namespace Csharp.Editor.UnitTests.Terminal.Emulation;

public sealed class TerminalEmulatorTests
{
    private static TerminalEmulator Create(int columns = 10, int rows = 4, int scrollback = 100) => new(columns, rows, scrollback);

    private static string[] Screen(TerminalEmulator terminal) =>
        [.. Enumerable.Range(0, terminal.Rows).Select(row => terminal.GetViewportLine(row).ToText())];

    [Fact(DisplayName = "Deve escrever texto e mover o cursor com CR e LF")]
    [Trait("Category", "Success")]
    public void Feed_TextWithNewLines_ShouldWriteLines()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed("abc\r\ndef");

        // Assert
        Screen(terminal).ShouldBe(["abc", "def", "", ""]);
        (terminal.CursorRow, terminal.CursorColumn).ShouldBe((1, 3));
    }

    [Fact(DisplayName = "Deve quebrar a linha só ao escrever depois da última coluna (quebra pendente)")]
    [Trait("Category", "Success")]
    public void Feed_TextReachingLastColumn_ShouldDeferWrap()
    {
        // Arrange
        var terminal = Create(columns: 5);

        // Act
        terminal.Feed("12345");
        var beforeWrap = (terminal.CursorRow, terminal.CursorColumn);
        terminal.Feed("6");

        // Assert
        beforeWrap.ShouldBe((0, 4));
        Screen(terminal).ShouldBe(["12345", "6", "", ""]);
        terminal.GetViewportLine(0).IsWrapped.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve cancelar a quebra pendente com CR, sem pular linha")]
    [Trait("Category", "Success")]
    public void Feed_CarriageReturnAfterLastColumn_ShouldNotWrap()
    {
        // Arrange
        var terminal = Create(columns: 5);

        // Act
        terminal.Feed("12345\rX");

        // Assert
        Screen(terminal).ShouldBe(["X2345", "", "", ""]);
    }

    [Fact(DisplayName = "Deve sobrescrever a última coluna quando DECAWM está desligado")]
    [Trait("Category", "Success")]
    public void Feed_AutoWrapDisabled_ShouldOverwriteLastColumn()
    {
        // Arrange
        var terminal = Create(columns: 5);

        // Act
        terminal.Feed("\e[?7l1234567");

        // Assert
        Screen(terminal).ShouldBe(["12347", "", "", ""]);
    }

    [Fact(DisplayName = "Deve manter a quebra de linha ligada depois de sair da tela alternativa (bug do spike)")]
    [Trait("Category", "Success")]
    public void Feed_LeavingAlternateScreen_ShouldKeepAutoWrap()
    {
        // Arrange
        var terminal = Create(columns: 5);

        // Act
        terminal.Feed("\e[?1049h\e[?1049l\e7\e8\ec1234567");

        // Assert
        terminal.AutoWrap.ShouldBeTrue();
        Screen(terminal).ShouldBe(["12345", "67", "", ""]);
    }

    [Fact(DisplayName = "Deve rolar para o histórico ao passar da última linha")]
    [Trait("Category", "Success")]
    public void Feed_MoreLinesThanRows_ShouldScrollIntoScrollback()
    {
        // Arrange
        var terminal = Create(rows: 3);

        // Act
        terminal.Feed("1\r\n2\r\n3\r\n4\r\n5");

        // Assert
        Screen(terminal).ShouldBe(["3", "4", "5"]);
        terminal.ScrollbackCount.ShouldBe(2);
        terminal.GetLine(0).ToText().ShouldBe("1");
        terminal.GetLine(1).ToText().ShouldBe("2");
    }

    [Fact(DisplayName = "Deve descartar as linhas mais antigas quando o histórico enche")]
    [Trait("Category", "Success")]
    public void Feed_ScrollbackFull_ShouldDropOldestLines()
    {
        // Arrange
        var terminal = Create(rows: 2, scrollback: 3);

        // Act
        terminal.Feed(string.Join("\r\n", Enumerable.Range(1, 10)));

        // Assert
        terminal.ScrollbackCount.ShouldBe(3);
        terminal.GetLine(0).ToText().ShouldBe("6");
        Screen(terminal).ShouldBe(["9", "10"]);
    }

    [Fact(DisplayName = "Deve rolar só dentro da região definida por DECSTBM, sem mexer no histórico")]
    [Trait("Category", "Success")]
    public void Feed_ScrollRegion_ShouldScrollOnlyInsideRegion()
    {
        // Arrange
        var terminal = Create(rows: 4);
        terminal.Feed("A\r\nB\r\nC\r\nD");

        // Act
        terminal.Feed("\e[2;3r\e[3;1H\nX");

        // Assert
        Screen(terminal).ShouldBe(["A", "C", "X", "D"]);
        terminal.ScrollbackCount.ShouldBe(0);
    }

    [Fact(DisplayName = "Deve inserir e remover linhas na posição do cursor (IL e DL)")]
    [Trait("Category", "Success")]
    public void Feed_InsertAndDeleteLines_ShouldShiftRows()
    {
        // Arrange
        var terminal = Create(rows: 4);
        terminal.Feed("A\r\nB\r\nC\r\nD");

        // Act
        terminal.Feed("\e[2;1H\e[L");
        var afterInsert = Screen(terminal);
        terminal.Feed("\e[M\e[M");

        // Assert
        afterInsert.ShouldBe(["A", "", "B", "C"]);
        Screen(terminal).ShouldBe(["A", "C", "", ""]);
    }

    [Fact(DisplayName = "Deve posicionar o cursor com CUP e mover com CUU, CUD, CUF e CUB")]
    [Trait("Category", "Success")]
    public void Feed_CursorMovement_ShouldMoveCursor()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed("\e[3;5H");
        var afterPosition = (terminal.CursorRow, terminal.CursorColumn);
        terminal.Feed("\e[2A\e[3C\e[B\e[10D");

        // Assert
        afterPosition.ShouldBe((2, 4));
        (terminal.CursorRow, terminal.CursorColumn).ShouldBe((1, 0));
    }

    [Theory(DisplayName = "Deve apagar parte da linha conforme o modo do EL")]
    [Trait("Category", "Success")]
    [InlineData(0, "ab")]
    [InlineData(1, "   def")]
    [InlineData(2, "")]
    public void Feed_EraseInLine_ShouldClearSelectedPart(int mode, string expected)
    {
        // Arrange
        var terminal = Create();
        terminal.Feed("abcdef\e[1;3H");

        // Act
        terminal.Feed($"\e[{mode}K");

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe(expected);
    }

    [Fact(DisplayName = "Deve apagar a tela abaixo do cursor com ED 0 e a tela toda com ED 2")]
    [Trait("Category", "Success")]
    public void Feed_EraseInDisplay_ShouldClearScreen()
    {
        // Arrange
        var terminal = Create(rows: 3);
        terminal.Feed("111\r\n222\r\n333\e[2;2H");

        // Act
        terminal.Feed("\e[J");
        var afterBelow = Screen(terminal);
        terminal.Feed("\e[2J");

        // Assert
        afterBelow.ShouldBe(["111", "2", ""]);
        Screen(terminal).ShouldBe(["", "", ""]);
    }

    [Fact(DisplayName = "Deve inserir, remover e apagar caracteres (ICH, DCH, ECH)")]
    [Trait("Category", "Success")]
    public void Feed_CharacterEditing_ShouldShiftCells()
    {
        // Arrange
        var terminal = Create();
        terminal.Feed("abcdef\e[1;2H");

        // Act
        terminal.Feed("\e[2@");
        var afterInsert = terminal.GetViewportLine(0).ToText();
        terminal.Feed("\e[3P");
        var afterDelete = terminal.GetViewportLine(0).ToText();
        terminal.Feed("\e[2X");

        // Assert
        afterInsert.ShouldBe("a  bcdef");
        afterDelete.ShouldBe("acdef");
        terminal.GetViewportLine(0).ToText().ShouldBe("a  ef");
    }

    [Fact(DisplayName = "Deve avançar até a próxima parada de tabulação a cada 8 colunas")]
    [Trait("Category", "Success")]
    public void Feed_Tab_ShouldMoveToNextTabStop()
    {
        // Arrange
        var terminal = Create(columns: 20);

        // Act
        terminal.Feed("a\tb\tc");

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe("a       b       c");
    }

    [Fact(DisplayName = "Deve aplicar cores de 16, 256 e truecolor e os estilos do SGR")]
    [Trait("Category", "Success")]
    public void Feed_SelectGraphicRendition_ShouldSetCellAttributes()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed("\e[1;31mA\e[38;5;208;48;2;10;20;30mB\e[38:2::1:2:3;4;7mC\e[0mD\e[92mE");

        // Assert
        var line = terminal.GetViewportLine(0);
        line[0].Foreground.ShouldBe(TerminalColor.Indexed(1));
        line[0].Style.ShouldBe(CellStyle.Bold);
        line[1].Foreground.ShouldBe(TerminalColor.Indexed(208));
        line[1].Background.ShouldBe(TerminalColor.FromRgb(10, 20, 30));
        line[2].Foreground.ShouldBe(TerminalColor.FromRgb(1, 2, 3));
        line[2].Style.ShouldBe(CellStyle.Bold | CellStyle.Underline | CellStyle.Inverse);
        line[3].ShouldBe(new TerminalCell('D', 1, default, default, CellStyle.None));
        line[4].Foreground.ShouldBe(TerminalColor.Indexed(10));
    }

    [Fact(DisplayName = "Deve trocar para a tela alternativa e voltar à principal com o conteúdo e o cursor intactos")]
    [Trait("Category", "Success")]
    public void Feed_AlternateScreen_ShouldPreserveNormalScreen()
    {
        // Arrange
        var terminal = Create();
        terminal.Feed("shell$ ");

        // Act
        terminal.Feed("\e[?1049h\e[H\e[2Jvim");
        var alternate = (terminal.IsAlternateScreen, Screen(terminal)[0]);
        terminal.Feed("\e[?1049l");

        // Assert
        alternate.ShouldBe((true, "vim"));
        terminal.IsAlternateScreen.ShouldBeFalse();
        Screen(terminal)[0].ShouldBe("shell$");
        (terminal.CursorRow, terminal.CursorColumn).ShouldBe((0, 7));
    }

    [Fact(DisplayName = "Deve ocupar duas células com caractere largo e quebrar antes dele na última coluna")]
    [Trait("Category", "Success")]
    public void Feed_WideCharacter_ShouldUseTwoCells()
    {
        // Arrange
        var terminal = Create(columns: 5);

        // Act
        terminal.Feed("ab界cd漢");

        // Assert
        var first = terminal.GetViewportLine(0);
        first[2].Width.ShouldBe((byte)2);
        first[3].IsContinuation.ShouldBeTrue();
        first.ToText().ShouldBe("ab界c");
        terminal.GetViewportLine(1).ToText().ShouldBe("d漢");
    }

    [Fact(DisplayName = "Deve juntar a marca combinante ao caractere anterior")]
    [Trait("Category", "Success")]
    public void Feed_CombiningMark_ShouldAttachToPreviousCell()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed("e\u0301x");

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe("e\u0301x");
        terminal.CursorColumn.ShouldBe(2);
    }

    [Fact(DisplayName = "Deve decodificar UTF-8 partido entre duas leituras")]
    [Trait("Category", "Success")]
    public void Feed_Utf8SplitAcrossReads_ShouldDecode()
    {
        // Arrange
        var terminal = Create();
        var bytes = Encoding.UTF8.GetBytes("ação🙂");

        // Act
        foreach (var value in bytes)
            terminal.Feed([value]);

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe("ação🙂");
    }

    [Fact(DisplayName = "Deve trocar byte UTF-8 inválido pelo caractere de substituição")]
    [Trait("Category", "Failed")]
    public void Feed_InvalidUtf8_ShouldWriteReplacementCharacter()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed([(byte)'a', 0xFF, 0xC3, (byte)'b']);

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe("a\uFFFD\uFFFDb");
    }

    [Fact(DisplayName = "Deve ignorar sequência desconhecida e DCS sem afetar o texto")]
    [Trait("Category", "Failed")]
    public void Feed_UnknownSequences_ShouldBeIgnored()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed("a\e[?999;5zb\ePzz\e\\c\e[>4;2md");

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe("abcd");
    }

    [Fact(DisplayName = "Deve responder ao DSR com a posição do cursor e ao DA com o tipo de terminal")]
    [Trait("Category", "Success")]
    public void Feed_DeviceQueries_ShouldReply()
    {
        // Arrange
        var terminal = Create();
        var replies = new List<string>();
        terminal.Reply += bytes => replies.Add(Encoding.ASCII.GetString(bytes));

        // Act
        terminal.Feed("\e[2;3H\e[6n\e[c\e[5n");

        // Assert
        replies.ShouldBe(["\e[2;3R", "\e[?62;22c", "\e[0n"]);
    }

    [Fact(DisplayName = "Deve atualizar o título pela sequência OSC terminada em BEL ou ST")]
    [Trait("Category", "Success")]
    public void Feed_OscTitle_ShouldSetTitle()
    {
        // Arrange
        var terminal = Create();
        var titles = new List<string>();
        terminal.TitleChanged += titles.Add;

        // Act
        terminal.Feed("\e]0;primeiro\a\e]2;segundo\e\\texto");

        // Assert
        titles.ShouldBe(["primeiro", "segundo"]);
        terminal.Title.ShouldBe("segundo");
        terminal.GetViewportLine(0).ToText().ShouldBe("texto");
    }

    [Fact(DisplayName = "Deve ligar e desligar os modos de teclado, cursor e colagem")]
    [Trait("Category", "Success")]
    public void Feed_PrivateModes_ShouldToggleFlags()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed("\e[?1h\e[?25l\e[?2004h\e[?1002;1006h");
        var enabled = (terminal.ApplicationCursorKeys, terminal.CursorVisible, terminal.BracketedPaste, terminal.MouseTracking, terminal.SgrMouse);
        terminal.Feed("\e[?1l\e[?25h\e[?2004l\e[?1002;1006l");

        // Assert
        enabled.ShouldBe((true, false, true, MouseTracking.Drag, true));
        (terminal.ApplicationCursorKeys, terminal.CursorVisible, terminal.BracketedPaste, terminal.MouseTracking, terminal.SgrMouse)
            .ShouldBe((false, true, false, MouseTracking.None, false));
    }

    [Fact(DisplayName = "Deve desenhar as linhas do conjunto DEC Special Graphics")]
    [Trait("Category", "Success")]
    public void Feed_DecSpecialGraphics_ShouldMapLineDrawing()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed("\e(0lqk\e(Bx");

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe("┌─┐x");
    }

    [Fact(DisplayName = "Deve repetir o último caractere com REP")]
    [Trait("Category", "Success")]
    public void Feed_Repeat_ShouldRepeatLastCharacter()
    {
        // Arrange
        var terminal = Create();

        // Act
        terminal.Feed("-\e[4b");

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe("-----");
    }

    [Fact(DisplayName = "Deve puxar linhas do histórico ao aumentar a altura, mantendo o cursor no texto")]
    [Trait("Category", "Success")]
    public void Resize_MoreRows_ShouldPullFromScrollback()
    {
        // Arrange
        var terminal = Create(rows: 2);
        terminal.Feed("1\r\n2\r\n3\r\n4");

        // Act
        terminal.Resize(10, 4);

        // Assert
        Screen(terminal).ShouldBe(["1", "2", "3", "4"]);
        terminal.ScrollbackCount.ShouldBe(0);
        (terminal.CursorRow, terminal.CursorColumn).ShouldBe((3, 1));
    }

    [Fact(DisplayName = "Deve cortar primeiro as linhas vazias abaixo do cursor ao diminuir a altura")]
    [Trait("Category", "Success")]
    public void Resize_FewerRows_ShouldDropRowsBelowCursorFirst()
    {
        // Arrange
        var terminal = Create(rows: 5);
        terminal.Feed("a\r\nb\r\nc");

        // Act
        terminal.Resize(10, 2);

        // Assert
        Screen(terminal).ShouldBe(["b", "c"]);
        terminal.ScrollbackCount.ShouldBe(1);
        terminal.CursorRow.ShouldBe(1);
    }

    [Fact(DisplayName = "Deve manter o conteúdo e prender o cursor ao diminuir a largura")]
    [Trait("Category", "Success")]
    public void Resize_FewerColumns_ShouldClampCursor()
    {
        // Arrange
        var terminal = Create(columns: 10);
        terminal.Feed("abcdefghi");

        // Act
        terminal.Resize(4, 4);

        // Assert
        terminal.GetViewportLine(0).ToText().ShouldBe("abcd");
        terminal.CursorColumn.ShouldBe(3);
    }

    [Fact(DisplayName = "Deve voltar ao estado inicial com RIS")]
    [Trait("Category", "Success")]
    public void Feed_FullReset_ShouldClearScreenAndModes()
    {
        // Arrange
        var terminal = Create();
        terminal.Feed("abc\e[?7l\e[?1h\e[31m");

        // Act
        terminal.Feed("\ecx");

        // Assert
        Screen(terminal).ShouldBe(["x", "", "", ""]);
        terminal.AutoWrap.ShouldBeTrue();
        terminal.ApplicationCursorKeys.ShouldBeFalse();
        terminal.GetViewportLine(0)[0].Foreground.ShouldBe(TerminalColor.Default);
    }
}