using Bogus;

using Csharp.Editor.Core.Editing;

namespace Csharp.Editor.UnitTests.Core.Editing;

public sealed class LineDiffTests
{
    private static string Text(IEnumerable<DiffLine> lines, DiffLineKind except) =>
        string.Join('\n', lines.Where(line => line.Kind != except).Select(line => line.Text));

    [Fact(DisplayName = "Deve mostrar a linha removida antes da adicionada, com o número de cada lado")]
    [Trait("Category", "Success")]
    public void Compute_ChangedLine_ShouldListRemovedThenAdded()
    {
        // Act
        var diff = LineDiff.Compute("a\nb\nc", "a\nB\nnova\nc");

        // Assert
        diff.Lines.ShouldBe(
        [
            new DiffLine(DiffLineKind.Unchanged, "a", 1),
            new DiffLine(DiffLineKind.Removed, "b", 2),
            new DiffLine(DiffLineKind.Added, "B", 2),
            new DiffLine(DiffLineKind.Added, "nova", 3),
            new DiffLine(DiffLineKind.Unchanged, "c", 4),
        ]);
        (diff.Added, diff.Removed, diff.FirstChange).ShouldBe((2, 1, 1));
    }

    [Fact(DisplayName = "Deve manter como iguais as linhas comuns entre dois trechos alterados")]
    [Trait("Category", "Success")]
    public void Compute_TwoHunks_ShouldKeepCommonLines()
    {
        // Act
        var diff = LineDiff.Compute("um\ndois\ntres\nquatro\ncinco", "UM\ndois\ntres\nquatro\nCINCO");

        // Assert
        diff.Lines.Count(line => line.Kind == DiffLineKind.Unchanged).ShouldBe(3);
        (diff.Added, diff.Removed).ShouldBe((2, 2));
    }

    [Fact(DisplayName = "Não deve ver diferença quando só a quebra de linha muda")]
    [Trait("Category", "Success")]
    public void Compute_OnlyLineEndingsDiffer_ShouldHaveNoChanges()
    {
        // Act
        var diff = LineDiff.Compute("a\r\nb\r\n", "a\nb\n");

        // Assert
        diff.HasChanges.ShouldBeFalse();
        diff.FirstChange.ShouldBe(-1);
    }

    [Fact(DisplayName = "Deve listar tudo como adicionado quando o arquivo é novo")]
    [Trait("Category", "Success")]
    public void Compute_EmptyOldText_ShouldAddEverything()
    {
        // Act
        var diff = LineDiff.Compute(string.Empty, "a\nb");

        // Assert
        (diff.Added, diff.Removed, diff.Lines.Count).ShouldBe((2, 0, 2));
    }

    [Theory(DisplayName = "Deve permitir remontar os dois textos a partir do diff")]
    [Trait("Category", "Success")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Compute_RandomTexts_ShouldRebuildBothSides(int seed)
    {
        // Arrange
        var random = new Randomizer(seed);
        var before = string.Join('\n', random.ArrayElements(["a", "b", "c", "d", "", "{", "}"], 7).Concat(random.Digits(60).Select(digit => $"{digit % 4}")));
        var after = string.Join('\n', random.Digits(70).Select(digit => $"{digit % 4}").Append("}"));

        // Act
        var diff = LineDiff.Compute(before, after);

        // Assert
        Text(diff.Lines, except: DiffLineKind.Added).ShouldBe(before);
        Text(diff.Lines, except: DiffLineKind.Removed).ShouldBe(after);
    }

    [Fact(DisplayName = "Deve continuar exato quando os textos passam do limite de diferenças procuradas")]
    [Trait("Category", "Success")]
    public void Compute_BeyondEditLimit_ShouldStillRebuildBothSides()
    {
        // Arrange
        var before = string.Join('\n', Enumerable.Range(0, 1_500).Select(i => $"antiga {i}"));
        var after = string.Join('\n', Enumerable.Range(0, 1_500).Select(i => $"nova {i}"));

        // Act
        var diff = LineDiff.Compute(before, after);

        // Assert
        Text(diff.Lines, except: DiffLineKind.Added).ShouldBe(before);
        Text(diff.Lines, except: DiffLineKind.Removed).ShouldBe(after);
    }
}