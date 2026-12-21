using Csharp.Editor.App.Features.Terminal;

namespace Csharp.Editor.UnitTests.App.Features.Terminal;

public sealed class ExternalTerminalTests
{
    private const string Directory = "/repo/Lup";

    [Fact(DisplayName = "Deve abrir o Terminal do macOS com open -a na pasta por padrão")]
    [Trait("Category", "Success")]
    public void Candidates_MacOSDefault_ShouldUseOpenWithTerminal()
    {
        // Act
        var candidates = ExternalTerminal.Candidates(TerminalPlatform.MacOS, application: null, Directory);

        // Assert
        var start = candidates.ShouldHaveSingleItem();
        start.FileName.ShouldBe("open");
        start.ArgumentList.ShouldBe(["-a", "Terminal", Directory]);
    }

    [Fact(DisplayName = "Deve usar o app de terminal configurado no macOS")]
    [Trait("Category", "Success")]
    public void Candidates_MacOSCustomApp_ShouldUseConfiguredApp()
    {
        // Act
        var candidates = ExternalTerminal.Candidates(TerminalPlatform.MacOS, "Ghostty", Directory);

        // Assert
        candidates.ShouldHaveSingleItem().ArgumentList.ShouldBe(["-a", "Ghostty", Directory]);
    }

    [Fact(DisplayName = "Deve tentar Windows Terminal e cair para PowerShell e cmd no Windows")]
    [Trait("Category", "Success")]
    public void Candidates_WindowsDefault_ShouldFallBack()
    {
        // Act
        var candidates = ExternalTerminal.Candidates(TerminalPlatform.Windows, application: null, Directory);

        // Assert
        candidates.Select(start => start.FileName).ShouldBe(["wt", "pwsh", "powershell", "cmd"]);
        candidates[0].ArgumentList.ShouldBe(["-d", Directory]);
        candidates.ShouldAllBe(start => start.WorkingDirectory == Directory && !start.UseShellExecute);
    }

    [Fact(DisplayName = "Deve tentar x-terminal-emulator, gnome-terminal e konsole no Linux")]
    [Trait("Category", "Success")]
    public void Candidates_LinuxDefault_ShouldFallBack()
    {
        // Act
        var candidates = ExternalTerminal.Candidates(TerminalPlatform.Linux, application: null, Directory);

        // Assert
        candidates.Select(start => start.FileName).ShouldBe(["x-terminal-emulator", "gnome-terminal", "konsole"]);
        candidates[1].ArgumentList.ShouldBe([$"--working-directory={Directory}"]);
    }

    [Fact(DisplayName = "Deve falhar com NotFound quando a pasta não existir")]
    [Trait("Category", "Failed")]
    public async Task OpenAsync_MissingDirectory_ShouldFail()
    {
        // Arrange
        var terminal = new ExternalTerminal();

        // Act
        var result = await terminal.OpenAsync(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")), TestContext.Current.CancellationToken);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe("terminal_directory_not_found");
    }
}