using Csharp.Editor.Data.Sessions;

namespace Csharp.Editor.UnitTests.Data;

public sealed class KeptValuesTests
{
    [Fact(DisplayName = "Deve achar o valor guardado e esquecer os mais antigos ao passar do teto")]
    [Trait("Category", "Success")]
    public void KeptValues_OverLimit_ShouldEvictOldest()
    {
        // Arrange
        var kept = new KeptValues();
        var big = new string('a', (int)(Limits.KeptValueChars / 2) + 1);

        // Act
        kept.Keep("p1", 0, 0, big);
        kept.Keep("p2", 0, 0, big);

        // Assert
        kept.Find("p1", 0, 0).ShouldBeNull();
        kept.Find("p2", 0, 0).ShouldBe(big);
    }
}