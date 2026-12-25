using Csharp.Editor.Debugging.Running;

namespace Csharp.Editor.UnitTests.Architecture;

public sealed class DebuggingDependenciesTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "Csharp.Editor.App",
        "Csharp.Editor.Terminal",
        "Csharp.Editor.Testing",
        "Csharp.Editor.Data",
        "Avalonia",
        "AvaloniaEdit",
        "Semi.",
        "CommunityToolkit",
    ];

    [Fact(DisplayName = "Debugging não deve referenciar UI, a App, o Terminal, o Testing nem o Data")]
    [Trait("Category", "Success")]
    public void DebuggingDependencies_ShouldNotReferenceUiOrOtherLayers()
    {
        // Arrange
        var debuggingAssembly = typeof(RunnableProjectLocator).Assembly;

        // Act
        var forbidden = debuggingAssembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => ForbiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        // Assert
        forbidden.ShouldBeEmpty();
    }
}