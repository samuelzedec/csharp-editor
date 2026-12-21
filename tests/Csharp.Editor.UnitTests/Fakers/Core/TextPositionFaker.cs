using Csharp.Editor.Core.Text;

namespace Csharp.Editor.UnitTests.Fakers.Core;

internal static class TextPositionFaker
{
    public static TextPosition Generate() => Generate(new Faker());

    public static TextPosition Generate(Faker faker) =>
        new(faker.Random.Int(0, 2_000), faker.Random.Int(0, 200));
}
