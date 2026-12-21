using Csharp.Editor.App.Features.Markdown;

namespace Csharp.Editor.UnitTests.App.Features.Markdown;

public sealed class ScrollSyncTests
{
    private static readonly double[] EditorAnchors = [0, 100, 300, 1000];
    private static readonly double[] PreviewAnchors = [0, 40, 400, 900];

    [Theory(DisplayName = "Deve interpolar a posição entre os blocos correspondentes")]
    [InlineData(0, 0)]
    [InlineData(50, 20)]
    [InlineData(100, 40)]
    [InlineData(200, 220)]
    [InlineData(300, 400)]
    [InlineData(650, 650)]
    [Trait("Category", "Success")]
    public void Map_BetweenAnchors_ShouldInterpolate(double position, double expected)
    {
        // Act & Assert
        ScrollSync.Map(position, EditorAnchors, PreviewAnchors).ShouldBe(expected, 0.001);
    }

    [Fact(DisplayName = "Deve ser reversível: rolar a pré-visualização leva o editor ao mesmo bloco")]
    [Trait("Category", "Success")]
    public void Map_Reverse_ShouldRoundTrip()
    {
        // Act
        var preview = ScrollSync.Map(240, EditorAnchors, PreviewAnchors);

        // Assert
        ScrollSync.Map(preview, PreviewAnchors, EditorAnchors).ShouldBe(240, 0.001);
    }

    [Fact(DisplayName = "Deve tratar âncoras vazias, repetidas e posições depois do fim")]
    [Trait("Category", "Success")]
    public void Map_EdgeCases_ShouldStayFinite()
    {
        // Act & Assert
        ScrollSync.Map(10, [], []).ShouldBe(0);
        ScrollSync.Map(1200, EditorAnchors, PreviewAnchors).ShouldBe(1100);
        ScrollSync.Map(100, [0, 100, 100, 200], [0, 10, 50, 60]).ShouldBe(10);
        ScrollSync.Monotonic([0, 50, 20, 80]).ShouldBe([0, 50, 50, 80]);
    }
}