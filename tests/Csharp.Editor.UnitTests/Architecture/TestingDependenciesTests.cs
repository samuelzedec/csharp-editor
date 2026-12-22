using Csharp.Editor.Testing.Projects;

namespace Csharp.Editor.UnitTests.Architecture;

public sealed class TestingDependenciesTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "Csharp.Editor.App",
        "Csharp.Editor.Terminal",
        "Avalonia",
        "AvaloniaEdit",
        "Semi.",
        "CommunityToolkit",
    ];

    [Fact(DisplayName = "Testing não deve referenciar UI, a App nem o Terminal")]
    [Trait("Category", "Success")]
    public void TestingDependencies_ShouldNotReferenceUiOrOtherLayers()
    {
        // Arrange
        var testingAssembly = typeof(TestProjectLocator).Assembly;

        // Act
        var forbidden = testingAssembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => ForbiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        // Assert
        forbidden.ShouldBeEmpty();
    }
}