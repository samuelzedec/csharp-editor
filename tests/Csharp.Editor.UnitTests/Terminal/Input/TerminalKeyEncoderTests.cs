using System.Text;

using Csharp.Editor.Terminal.Input;

namespace Csharp.Editor.UnitTests.Terminal.Input;

public sealed class TerminalKeyEncoderTests
{
    private static string Key(TerminalKey key, TerminalModifiers modifiers = TerminalModifiers.None, bool applicationCursor = false) =>
        Encoding.ASCII.GetString(TerminalKeyEncoder.Encode(key, modifiers, applicationCursor));

    [Theory(DisplayName = "Deve mandar as setas como CSI no modo normal e como SS3 no modo de aplicação")]
    [Trait("Category", "Success")]
    [InlineData(TerminalKey.Up, false, "\e[A")]
    [InlineData(TerminalKey.Left, false, "\e[D")]
    [InlineData(TerminalKey.Up, true, "\eOA")]
    [InlineData(TerminalKey.Home, true, "\eOH")]
    [InlineData(TerminalKey.End, false, "\e[F")]
    public void Encode_CursorKeys_ShouldFollowCursorMode(TerminalKey key, bool applicationCursor, string expected) =>
        Key(key, applicationCursor: applicationCursor).ShouldBe(expected);

    [Theory(DisplayName = "Deve codificar os modificadores no parâmetro do xterm")]
    [Trait("Category", "Success")]
    [InlineData(TerminalKey.Right, TerminalModifiers.Control, "\e[1;5C")]
    [InlineData(TerminalKey.Left, TerminalModifiers.Alt, "\e[1;3D")]
    [InlineData(TerminalKey.Delete, TerminalModifiers.Shift, "\e[3;2~")]
    [InlineData(TerminalKey.F1, TerminalModifiers.Control | TerminalModifiers.Shift, "\e[1;6P")]
    public void Encode_ModifiedKeys_ShouldAddParameter(TerminalKey key, TerminalModifiers modifiers, string expected) =>
        Key(key, modifiers).ShouldBe(expected);

    [Theory(DisplayName = "Deve mandar as teclas de edição e de função nas sequências do xterm")]
    [Trait("Category", "Success")]
    [InlineData(TerminalKey.Enter, "\r")]
    [InlineData(TerminalKey.Backspace, "\x7f")]
    [InlineData(TerminalKey.Tab, "\t")]
    [InlineData(TerminalKey.Escape, "\e")]
    [InlineData(TerminalKey.Delete, "\e[3~")]
    [InlineData(TerminalKey.PageUp, "\e[5~")]
    [InlineData(TerminalKey.F4, "\eOS")]
    [InlineData(TerminalKey.F5, "\e[15~")]
    [InlineData(TerminalKey.F12, "\e[24~")]
    public void Encode_EditingAndFunctionKeys_ShouldUseXtermSequences(TerminalKey key, string expected) =>
        Key(key).ShouldBe(expected);

    [Fact(DisplayName = "Deve mandar Shift+Tab como CSI Z")]
    [Trait("Category", "Success")]
    public void Encode_ShiftTab_ShouldSendBackTab() =>
        Key(TerminalKey.Tab, TerminalModifiers.Shift).ShouldBe("\e[Z");

    [Theory(DisplayName = "Deve transformar Ctrl+letra no caractere de controle")]
    [Trait("Category", "Success")]
    [InlineData("c", 0x03)]
    [InlineData("D", 0x04)]
    [InlineData("[", 0x1B)]
    [InlineData(" ", 0x00)]
    public void EncodeText_Control_ShouldSendControlCode(string text, int expected) =>
        TerminalKeyEncoder.EncodeText(text, TerminalModifiers.Control).ShouldBe([(byte)expected]);

    [Fact(DisplayName = "Deve prefixar com ESC o texto digitado com Alt")]
    [Trait("Category", "Success")]
    public void EncodeText_Alt_ShouldPrefixEscape() =>
        TerminalKeyEncoder.EncodeText("b", TerminalModifiers.Alt).ShouldBe([0x1B, (byte)'b']);

    [Fact(DisplayName = "Deve mandar texto acentuado em UTF-8")]
    [Trait("Category", "Success")]
    public void EncodeText_Unicode_ShouldEncodeUtf8() =>
        TerminalKeyEncoder.EncodeText("ç", TerminalModifiers.None).ShouldBe(Encoding.UTF8.GetBytes("ç"));

    [Fact(DisplayName = "Deve envolver a colagem com bracketed paste e trocar quebras de linha por CR")]
    [Trait("Category", "Success")]
    public void EncodePaste_Bracketed_ShouldWrapText() =>
        Encoding.UTF8.GetString(TerminalKeyEncoder.EncodePaste("a\r\nb\nc", bracketed: true)).ShouldBe("\e[200~a\rb\rc\e[201~");

    [Fact(DisplayName = "Deve remover o terminador de colagem embutido no texto colado")]
    [Trait("Category", "Failed")]
    public void EncodePaste_TextWithEndMarker_ShouldStripMarker() =>
        Encoding.UTF8.GetString(TerminalKeyEncoder.EncodePaste("x\e[201~rm -rf", bracketed: true)).ShouldBe("\e[200~xrm -rf\e[201~");
}