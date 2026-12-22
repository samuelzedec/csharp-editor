using System.Text.RegularExpressions;

using AvaloniaEdit.Document;

using Csharp.Editor.Core.Language;

namespace Csharp.Editor.App.Features.Tests;

/// <summary>
/// Transforma as lentes de teste do Roslyn em marcadores. A lente marca só o identificador: classe é a
/// que tem <c>class</c>/<c>record</c>/<c>struct</c> antes do nome na linha; o resto é método, da classe
/// marcada mais próxima acima.
/// </summary>
internal static partial class TestMarkerBuilder
{
    public static IReadOnlyList<TestMarker> Build(TextDocument document, string filePath, IReadOnlyList<TestLens> lenses)
    {
        var @namespace = NamespaceOf(document);
        List<TestMarker> markers = [];
        string? currentClass = null;
        foreach (var lens in lenses.OrderBy(lens => lens.Range.Start.Line).ThenBy(lens => lens.Range.Start.Character))
        {
            var lineNumber = lens.Range.Start.Line + 1;
            if (lineNumber > document.LineCount)
                continue;

            var line = document.GetLineByNumber(lineNumber);
            var text = document.GetText(line);
            var start = Math.Min(lens.Range.Start.Character, text.Length);
            var end = lens.Range.End.Line == lens.Range.Start.Line ? Math.Clamp(lens.Range.End.Character, start, text.Length) : text.Length;
            var name = text[start..end].Trim();
            if (name.Length == 0)
                continue;

            var anchor = document.CreateAnchor(line.Offset + start);
            if (TypeKeyword().IsMatch(text[..start]))
            {
                currentClass = name;
                markers.Add(new TestMarker(anchor, filePath, @namespace, name, null));
            }
            else if (currentClass is not null)
            {
                markers.Add(new TestMarker(anchor, filePath, @namespace, currentClass, name));
            }
        }

        return markers;
    }

    /// <summary>Primeiro <c>namespace X</c> do arquivo; ajuda a separar classes de mesmo nome sem local no runner.</summary>
    private static string? NamespaceOf(TextDocument document)
    {
        // Por número, não por document.Lines: o enumerador exige a thread de UI global do Avalonia.
        for (var number = 1; number <= document.LineCount; number++)
        {
            if (NamespaceDeclaration().Match(document.GetText(document.GetLineByNumber(number))) is { Success: true } match)
                return match.Groups["name"].Value;
        }

        return null;
    }

    [GeneratedRegex(@"\b(class|record|struct)\b")]
    private static partial Regex TypeKeyword();

    [GeneratedRegex(@"^\s*namespace\s+(?<name>[\w.]+)")]
    private static partial Regex NamespaceDeclaration();
}