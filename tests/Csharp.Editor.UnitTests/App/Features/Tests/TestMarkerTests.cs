using AvaloniaEdit.Document;

using Csharp.Editor.App.Features.Tests;
using Csharp.Editor.Core.Language;
using Csharp.Editor.Core.Testing;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.App.Features.Tests;

public sealed class TestMarkerTests
{
    private const string FilePath = "/work/Sample.Tests/CalcTests.cs";

    private const string Source = """
        using Xunit;

        namespace Sample.Tests;

        public sealed class CalcTests
        {
            [Fact]
            public void Add() { }

            [Theory]
            [InlineData(1)]
            public void Sum(int value) { }
        }
        """;

    private static TestLens Lens(int line, int character, int length) =>
        new(new TextRange(new TextPosition(line, character), new TextPosition(line, character + length)));

    private static IReadOnlyList<TestMarker> Build(string source = Source) =>
        TestMarkerBuilder.Build(new TextDocument(source), FilePath, [Lens(11, 16, 3), Lens(4, 20, 9), Lens(7, 16, 3)]);

    [Fact(DisplayName = "Deve separar classe e métodos pelas lentes, na ordem do arquivo e com o namespace")]
    [Trait("Category", "Success")]
    public void Build_ShouldCreateClassAndMethodMarkers()
    {
        // Act
        var markers = Build();

        // Assert
        markers.Select(marker => (marker.Line, marker.ClassName, marker.MethodName)).ShouldBe(
        [
            (5, "CalcTests", null),
            (8, "CalcTests", "Add"),
            (12, "CalcTests", "Sum"),
        ]);
        markers.ShouldAllBe(marker => marker.Namespace == "Sample.Tests" && marker.FilePath == FilePath);
        markers[0].IsClass.ShouldBeTrue();
    }

    [Fact(DisplayName = "Deve acompanhar a linha do marcador quando o texto acima muda")]
    [Trait("Category", "Success")]
    public void Line_AfterInsertAbove_ShouldFollowAnchor()
    {
        // Arrange
        var document = new TextDocument(Source);
        var marker = TestMarkerBuilder.Build(document, FilePath, [Lens(4, 20, 9), Lens(7, 16, 3)])[1];

        // Act
        document.Insert(0, "// cabeçalho\n");

        // Assert
        marker.Line.ShouldBe(9);
    }

    [Fact(DisplayName = "Não deve criar marcador de lente fora do documento ou sem classe acima")]
    [Trait("Category", "Failed")]
    public void Build_InvalidLenses_ShouldBeIgnored()
    {
        // Act
        var markers = TestMarkerBuilder.Build(new TextDocument(Source), FilePath, [Lens(7, 16, 3), Lens(99, 0, 3)]);

        // Assert
        markers.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve casar o teste pelo método, pela classe e pelo arquivo do runner")]
    [Trait("Category", "Success")]
    public void Matches_ShouldUseMethodClassAndFile()
    {
        // Arrange
        var add = Build()[1];
        var test = FakeTestSession.Test("CalcTests", "Add") with { Location = new TestLocation(FilePath, 9) };

        // Act
        var matches = add.Matches(test);

        // Assert
        matches.ShouldBeTrue();
        add.Matches(test with { MethodName = "Sum" }).ShouldBeFalse();
        add.Matches(test with { Location = new TestLocation("/work/Other.Tests/CalcTests.cs", 9) }).ShouldBeFalse();
        Build()[0].Matches(test with { MethodName = "Sum" }).ShouldBeTrue();
    }

    [Fact(DisplayName = "Sem arquivo no runner, deve casar pelo namespace; classe aninhada e genérica pelo nome simples")]
    [Trait("Category", "Success")]
    public void Matches_WithoutLocation_ShouldUseNamespaceAndSimpleName()
    {
        // Arrange
        var add = Build()[1];
        var test = FakeTestSession.Test("CalcTests", "Add") with { Location = null };

        // Act
        var sameNamespace = add.Matches(test);
        var otherNamespace = add.Matches(test with { Namespace = "Other.Tests" });

        // Assert
        sameNamespace.ShouldBeTrue();
        otherNamespace.ShouldBeFalse();
        TestMarker.SimpleName("Outer+CalcTests`1").ShouldBe("CalcTests");
        TestMarker.SimpleName("CalcTests<int>").ShouldBe("CalcTests");
    }
}