using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Core.Language;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class CompletionIconsTests
{
    [Fact(DisplayName = "Deve ter letra e cor para todo tipo de item de completion")]
    [Trait("Category", "Success")]
    public void BadgeFor_EveryKind_ShouldHaveLetterAndColor()
    {
        // Act
        var badges = Enum.GetValues<CompletionKind>().Select(CompletionIcons.BadgeFor).ToList();

        // Assert
        badges.ShouldAllBe(badge => badge.Letter.Length > 0 && badge.Color.StartsWith('#'));
    }

    [Fact(DisplayName = "Deve distinguir os tipos mais comuns por letra ou cor")]
    [Trait("Category", "Success")]
    public void BadgeFor_CommonKinds_ShouldBeDistinct()
    {
        // Arrange
        CompletionKind[] common =
        [
            CompletionKind.Class, CompletionKind.Struct, CompletionKind.Interface, CompletionKind.Enum, CompletionKind.Method,
            CompletionKind.Property, CompletionKind.Field, CompletionKind.Event, CompletionKind.Variable, CompletionKind.Keyword,
            CompletionKind.Constant, CompletionKind.EnumMember, CompletionKind.Snippet, CompletionKind.Module,
        ];

        // Act
        var badges = common.Select(CompletionIcons.BadgeFor).ToList();

        // Assert
        badges.Distinct().Count().ShouldBe(common.Length);
        CompletionIcons.BadgeFor(CompletionKind.Method).ShouldBe(CompletionIcons.BadgeFor(CompletionKind.Constructor));
    }
}