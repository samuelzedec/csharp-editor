using Csharp.Editor.Debugging.Debugging;

namespace Csharp.Editor.UnitTests.Debugging.Debugging;

public sealed class CommandLineArgumentsTests
{
    [Theory(DisplayName = "Deve dividir o commandLineArgs do perfil como o dotnet run")]
    [Trait("Category", "Success")]
    [InlineData("--sum", new[] { "--sum" })]
    [InlineData("  a   b ", new[] { "a", "b" })]
    [InlineData("--name \"Ana Maria\" x", new[] { "--name", "Ana Maria", "x" })]
    [InlineData("--json \\\"x\\\"", new[] { "--json", "\"x\"" })]
    [InlineData("\"\"", new[] { "" })]
    public void Split_CommandLine_ShouldReturnArguments(string commandLine, string[] expected)
    {
        // Act
        var arguments = CommandLineArguments.Split(commandLine);

        // Assert
        arguments.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve devolver nenhum argumento quando o perfil não tem commandLineArgs")]
    [Trait("Category", "Failed")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Split_Empty_ShouldReturnNothing(string? commandLine)
    {
        // Act
        var arguments = CommandLineArguments.Split(commandLine);

        // Assert
        arguments.ShouldBeEmpty();
    }
}