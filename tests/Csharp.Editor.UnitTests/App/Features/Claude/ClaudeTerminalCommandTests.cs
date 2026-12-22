using Csharp.Editor.App.Features.Claude;

namespace Csharp.Editor.UnitTests.App.Features.Claude;

public sealed class ClaudeTerminalCommandTests
{
    [Theory(DisplayName = "Deve pôr o caminho do Claude entre as aspas de cada shell e terminar com Enter")]
    [Trait("Category", "Success")]
    [InlineData("zsh", "/Users/ana/.local/bin/claude", "'/Users/ana/.local/bin/claude'\r")]
    [InlineData("bash", "/home/d'arc/bin/claude", "'/home/d'\\''arc/bin/claude'\r")]
    [InlineData("pwsh", @"C:\Users\d'arc\claude.exe", @"& 'C:\Users\d''arc\claude.exe'" + "\r")]
    [InlineData("PowerShell", @"C:\Tools\claude.exe", @"& 'C:\Tools\claude.exe'" + "\r")]
    [InlineData("cmd", @"C:\Program Files\claude.exe", "\"C:\\Program Files\\claude.exe\"\r")]
    public void For_FoundExecutable_ShouldQuoteForShell(string shell, string executable, string expected)
    {
        // Act
        var line = ClaudeTerminalCommand.For(shell, executable);

        // Assert
        line.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve usar o claude do PATH quando o executável não foi encontrado")]
    [Trait("Category", "Failed")]
    [InlineData(null)]
    [InlineData(" ")]
    public void For_NoExecutable_ShouldUsePath(string? executable)
    {
        // Act
        var line = ClaudeTerminalCommand.For("zsh", executable);

        // Assert
        line.ShouldBe("claude\r");
    }
}