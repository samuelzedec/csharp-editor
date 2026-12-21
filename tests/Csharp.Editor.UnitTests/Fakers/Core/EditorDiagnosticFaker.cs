using Csharp.Editor.Core.Diagnostics;

namespace Csharp.Editor.UnitTests.Fakers.Core;

internal static class EditorDiagnosticFaker
{
    public static Faker<EditorDiagnostic> WithSeverity(DiagnosticSeverity severity) =>
        new Faker<EditorDiagnostic>()
            .CustomInstantiator(faker => new EditorDiagnostic(
                DocumentUriFaker.Generate(),
                TextRangeFaker.Generate(faker),
                severity,
                faker.Lorem.Sentence(),
                $"CS{faker.Random.Int(1000, 9999)}",
                "csharp"));

    public static Faker<EditorDiagnostic> Any() =>
        new Faker<EditorDiagnostic>()
            .CustomInstantiator(faker => WithSeverity(faker.PickRandom<DiagnosticSeverity>()).Generate());
}
