using Csharp.Editor.Core.Language;

namespace Csharp.Editor.UnitTests.Fakers.Core;

internal static class CompletionEntryFaker
{
    public static CompletionEntry WithLabel(string label) =>
        new(label, new Faker().PickRandom<CompletionKind>());

    public static Faker<CompletionEntry> Any() =>
        new Faker<CompletionEntry>()
            .CustomInstantiator(faker => new CompletionEntry(faker.Random.AlphaNumeric(8), faker.PickRandom<CompletionKind>()));
}
