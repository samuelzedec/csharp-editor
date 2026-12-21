using Csharp.Editor.Terminal.Emulation;

namespace Csharp.Editor.UnitTests.Architecture;

public sealed class TerminalDependenciesTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "Csharp.Editor.Protocol",
        "Csharp.Editor.App",
        "Avalonia",
        "AvaloniaEdit",
        "Semi.",
        "CommunityToolkit",
    ];

    [Fact(DisplayName = "Terminal não deve referenciar UI, a App nem o Protocol")]
    [Trait("Category", "Success")]
    public void TerminalDependencies_ShouldNotReferenceUiOrOtherLayers()
    {
        // Arrange
        var terminalAssembly = typeof(TerminalEmulator).Assembly;

        // Act
        var forbidden = terminalAssembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => ForbiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        // Assert
        forbidden.ShouldBeEmpty();
    }
}