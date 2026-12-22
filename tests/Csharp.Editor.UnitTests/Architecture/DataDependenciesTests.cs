using Csharp.Editor.Data;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.UnitTests.Architecture;

public sealed class DataDependenciesTests
{
    private static readonly string[] DatabaseAssemblies = ["Csharp.Editor.Data", "Npgsql", "Oracle.ManagedDataAccess"];

    private static readonly string[] UiPrefixes = ["Csharp.Editor.App", "Avalonia", "AvaloniaEdit", "Semi.", "CommunityToolkit"];

    [Theory(DisplayName = "App e Protocol não devem carregar o módulo de dados nem driver de banco")]
    [Trait("Category", "Success")]
    [InlineData(typeof(Csharp.Editor.App.App))]
    [InlineData(typeof(DataServerClient))]
    public void Assembly_ShouldNotReferenceDatabaseDrivers(Type marker)
    {
        // Act
        var forbidden = References(marker).Where(name => DatabaseAssemblies.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))).ToList();

        // Assert
        forbidden.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Data não deve referenciar UI nem o Protocol")]
    [Trait("Category", "Success")]
    public void DataDependencies_ShouldNotReferenceUiOrProtocol()
    {
        // Act
        var forbidden = References(typeof(DataService))
            .Where(name => name == "Csharp.Editor.Protocol" || UiPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        // Assert
        forbidden.ShouldBeEmpty();
    }

    private static IEnumerable<string> References(Type marker) =>
        marker.Assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty);
}