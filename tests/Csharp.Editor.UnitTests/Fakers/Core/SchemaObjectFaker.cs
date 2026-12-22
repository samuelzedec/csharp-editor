using Csharp.Editor.Core.Data;

namespace Csharp.Editor.UnitTests.Fakers.Core;

internal static class SchemaObjectFaker
{
    public static Faker<SchemaObject> Of(string schema, ObjectKind kind) =>
        new Faker<SchemaObject>()
            .CustomInstantiator(faker => new SchemaObject(schema, $"{faker.Hacker.Noun().Replace(" ", "_", StringComparison.Ordinal)}_{faker.UniqueIndex}", kind));
}