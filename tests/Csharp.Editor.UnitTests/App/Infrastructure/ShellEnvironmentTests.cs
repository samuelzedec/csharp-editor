using System.Collections;

using Csharp.Editor.App.Infrastructure;

namespace Csharp.Editor.UnitTests.App.Infrastructure;

public sealed class ShellEnvironmentTests
{
    private const string Marker = "__CSHARP_EDITOR_ENV__";

    [Fact(DisplayName = "Deve ler só as variáveis entre os marcadores, separadas por NUL, inclusive valor com quebra de linha")]
    [Trait("Category", "Success")]
    public void Parse_OutputWithProfileNoise_ShouldReadVariables()
    {
        // Arrange
        var output = $"Bem-vindo ao zsh\n{Marker}PATH=/usr/local/share/dotnet:/usr/bin\0DOTNET_ROOT=/usr/local/share/dotnet\0MULTI=a\nb\0{Marker}tchau\n";

        // Act
        var variables = ShellEnvironment.Parse(output);

        // Assert
        variables.ShouldBe(new Dictionary<string, string>
        {
            ["PATH"] = "/usr/local/share/dotnet:/usr/bin",
            ["DOTNET_ROOT"] = "/usr/local/share/dotnet",
            ["MULTI"] = "a\nb",
        });
    }

    [Fact(DisplayName = "Não deve ler nada quando o shell não imprimiu os dois marcadores")]
    [Trait("Category", "Failed")]
    public void Parse_WithoutMarkers_ShouldBeEmpty()
    {
        // Act
        var variables = ShellEnvironment.Parse($"zsh: command not found\n{Marker}PATH=/bin");

        // Assert
        variables.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve trocar o PATH e só acrescentar as demais variáveis que o app não tem")]
    [Trait("Category", "Success")]
    public void Changes_ShouldOverridePathAndKeepExistingVariables()
    {
        // Arrange
        var current = new Hashtable { ["PATH"] = "/usr/bin:/bin", ["CSHARP_EDITOR_LOGS"] = "/tmp/logs", ["HOME"] = "/Users/ana" };
        var fromShell = new Dictionary<string, string>
        {
            ["PATH"] = "/usr/local/share/dotnet:/usr/bin:/bin",
            ["CSHARP_EDITOR_LOGS"] = "/outro",
            ["HOME"] = "/Users/ana",
            ["DOTNET_ROOT"] = "/usr/local/share/dotnet",
            ["PWD"] = "/Users/ana",
            ["SHLVL"] = "1",
        };

        // Act
        var changes = ShellEnvironment.Changes(current, fromShell);

        // Assert
        changes.ShouldBe(new Dictionary<string, string>
        {
            ["PATH"] = "/usr/local/share/dotnet:/usr/bin:/bin",
            ["DOTNET_ROOT"] = "/usr/local/share/dotnet",
        });
    }
}