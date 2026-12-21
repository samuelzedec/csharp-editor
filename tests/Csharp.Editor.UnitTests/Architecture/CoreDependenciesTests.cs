using Csharp.Editor.Core;

namespace Csharp.Editor.UnitTests.Architecture;

public sealed class CoreDependenciesTests
{
    private static readonly string[] ForbiddenPrefixes =
    [
        "Csharp.Editor.",
        "Avalonia",
        "AvaloniaEdit",
        "Semi.",
        "CommunityToolkit",
        "System.Text.Json",
        "Microsoft.Extensions",
    ];

    [Fact(DisplayName = "Core não deve referenciar outros projetos nem assemblies de UI ou JSON")]
    [Trait("Category", "Success")]
    public void CoreDependencies_ShouldNotReferenceOtherProjectsOrUiOrJson()
    {
        // Arrange
        var coreAssembly = typeof(CoreAssemblyMarker).Assembly;

        // Act
        var forbidden = coreAssembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => ForbiddenPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        // Assert
        forbidden.ShouldBeEmpty();
    }
}
