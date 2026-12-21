using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.Fakers.Core;

internal static class TextRangeFaker
{
    public static TextRange Generate() => Generate(new Faker());

    public static TextRange Generate(Faker faker)
    {
        var start = TextPositionFaker.Generate(faker);
        var end = new TextPosition(start.Line + faker.Random.Int(0, 5), start.Character + faker.Random.Int(1, 40));
        return new TextRange(start, end);
    }
}
