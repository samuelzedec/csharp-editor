using Csharp.Editor.Terminal.Sessions;

namespace Csharp.Editor.UnitTests.Terminal.Sessions;

public sealed class ShellLocatorTests
{
    [Fact(DisplayName = "Deve usar o $SHELL do usuário, como shell de login no macOS")]
    [Trait("Category", "Success")]
    public void Resolve_MacWithShell_ShouldUseLoginShell()
    {
        // Act
        var (shell, arguments) = ShellLocator.Resolve(isWindows: false, isMacOS: true, name => name == "SHELL" ? "/opt/homebrew/bin/fish" : null, _ => true);

        // Assert
        shell.ShouldBe("/opt/homebrew/bin/fish");
        arguments.ShouldBe(["-l"]);
    }

    [Fact(DisplayName = "Deve cair para zsh, bash ou sh quando o $SHELL não existir")]
    [Trait("Category", "Failed")]
    public void Resolve_MissingShell_ShouldFallBack()
    {
        // Act
        var (shell, arguments) = ShellLocator.Resolve(isWindows: false, isMacOS: false, name => name == "SHELL" ? "/nao/existe" : null, path => path == "/bin/bash");

        // Assert
        shell.ShouldBe("/bin/bash");
        arguments.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve preferir o PowerShell 7 no Windows e cair para o cmd sem PowerShell")]
    [Trait("Category", "Success")]
    public void Resolve_Windows_ShouldPreferPwsh()
    {
        // Arrange
        static string? Environment(string name) => name switch
        {
            "PATH" => @"C:\Windows\System32;C:\Program Files\PowerShell\7",
            "COMSPEC" => @"C:\Windows\System32\cmd.exe",
            _ => null,
        };

        // Act
        var withPwsh = ShellLocator.Resolve(isWindows: true, isMacOS: false, Environment, path => path.EndsWith("pwsh.exe", StringComparison.Ordinal));
        var without = ShellLocator.Resolve(isWindows: true, isMacOS: false, Environment, _ => false);

        // Assert
        withPwsh.Shell.ShouldEndWith("pwsh.exe");
        without.Shell.ShouldBe(@"C:\Windows\System32\cmd.exe");
    }
}