using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.Fakers.Core;

internal static class DocumentUriFaker
{
    public static string FilePath(Faker faker) =>
        Path.Combine(Path.GetTempPath(), faker.Random.AlphaNumeric(8), $"{faker.Hacker.Noun()} {faker.Random.AlphaNumeric(4)}.cs");

    public static DocumentUri Generate() => DocumentUri.FromFilePath(FilePath(new Faker()));
}
