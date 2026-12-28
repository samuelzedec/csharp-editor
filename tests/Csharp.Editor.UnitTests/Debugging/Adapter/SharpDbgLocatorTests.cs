using Csharp.Editor.Debugging.Adapter;

namespace Csharp.Editor.UnitTests.Debugging.Adapter;

public sealed class SharpDbgLocatorTests
{
    private static Func<string, string?> Variables(Dictionary<string, string> values) => name => values.GetValueOrDefault(name);

    [Fact(DisplayName = "Deve procurar na variável, ao lado da IDE, nos recursos do .app e no cache do NuGet, nessa ordem")]
    [Trait("Category", "Success")]
    public void Candidates_ShouldFollowOrder()
    {
        // Act
        var candidates = SharpDbgLocator.Candidates("/Apps/Csharp Editor.app/Contents/MacOS/", Variables(new() { ["CSHARP_EDITOR_SHARPDBG"] = "/x/SharpDbg.Cli.dll", ["HOME"] = "/Users/u" })).ToList();

        // Assert
        candidates.ShouldBe(
        [
            "/x/SharpDbg.Cli.dll",
            "/Apps/Csharp Editor.app/Contents/MacOS/sharpdbg/SharpDbg.Cli.dll",
            "/Apps/Csharp Editor.app/Contents/Resources/sharpdbg/SharpDbg.Cli.dll",
            $"/Users/u/.nuget/packages/sharpdbg.cli/{SharpDbgLocator.Version}/tools/net11.0/any/SharpDbg.Cli.dll",
        ]);
    }

    [Fact(DisplayName = "Deve usar a pasta NUGET_PACKAGES quando ela está definida")]
    [Trait("Category", "Success")]
    public void Candidates_CustomPackagesFolder_ShouldUseIt()
    {
        // Act
        var candidates = SharpDbgLocator.Candidates("/app/", Variables(new() { ["NUGET_PACKAGES"] = "/cache", ["HOME"] = "/Users/u" }));

        // Assert
        candidates.Last().ShouldStartWith("/cache/sharpdbg.cli/");
    }

    [Fact(DisplayName = "Deve achar o primeiro candidato que existe")]
    [Trait("Category", "Success")]
    public void Find_ShouldReturnFirstExisting()
    {
        // Act
        var found = SharpDbgLocator.Find("/app/", Variables(new() { ["HOME"] = "/Users/u" }), path => path.Contains("/Resources/", StringComparison.Ordinal) || path.Contains(".nuget", StringComparison.Ordinal));

        // Assert
        found.ShouldBe("/Resources/sharpdbg/SharpDbg.Cli.dll");
    }

    [Fact(DisplayName = "Deve ficar sem caminho quando o SharpDbg não está em lugar nenhum")]
    [Trait("Category", "Failed")]
    public void Find_Nothing_ShouldReturnNull()
    {
        // Act
        var found = SharpDbgLocator.Find("/app/", Variables([]), _ => false);

        // Assert
        found.ShouldBeNull();
    }

    [Fact(DisplayName = "Deve saber a versão do SharpDbg fixada no build")]
    [Trait("Category", "Success")]
    public void Version_ShouldComeFromBuild()
    {
        // Assert
        SharpDbgLocator.Version.ShouldNotBeNullOrWhiteSpace();
    }
}