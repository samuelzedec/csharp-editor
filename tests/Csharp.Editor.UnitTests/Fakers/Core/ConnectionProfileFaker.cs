using Csharp.Editor.Core.Data;

namespace Csharp.Editor.UnitTests.Fakers.Core;

internal static class ConnectionProfileFaker
{
    public static Faker<ConnectionProfile> Of(DatabaseKind kind) =>
        new Faker<ConnectionProfile>()
            .CustomInstantiator(faker => new ConnectionProfile(
                faker.Random.Guid().ToString("n"),
                faker.Company.CompanyName(),
                kind,
                faker.Internet.DomainName(),
                faker.Internet.Port(),
                faker.Database.Engine().Replace(" ", string.Empty, StringComparison.Ordinal),
                faker.Internet.UserName()));
}