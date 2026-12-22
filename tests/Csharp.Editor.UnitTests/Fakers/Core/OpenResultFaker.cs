using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Data;

namespace Csharp.Editor.UnitTests.Fakers.Core;

internal static class OpenResultFaker
{
    public static readonly EngineCapabilities PostgreSql = new(DatabaseKind.PostgreSql, [ObjectKind.Table, ObjectKind.View, ObjectKind.Function], HasServerOutput: false, HasDependencies: false);

    public static Faker<OpenResult> Of(string currentSchema) =>
        new Faker<OpenResult>()
            .CustomInstantiator(faker => new OpenResult(
                faker.Random.Guid().ToString("n"),
                new ServerInfo($"PostgreSQL {faker.System.Semver()}", "PostgreSQL"),
                currentSchema,
                PostgreSql));
}