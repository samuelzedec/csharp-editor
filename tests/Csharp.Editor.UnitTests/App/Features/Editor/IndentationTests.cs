using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Settings;

namespace Csharp.Editor.UnitTests.App.Features.Editor;

public sealed class IndentationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"indent-{Guid.NewGuid():N}");

    public IndentationTests() => Directory.CreateDirectory(Path.Combine(_root, "src"));

    private string FileWithEditorConfig(string editorConfig)
    {
        File.WriteAllText(Path.Combine(_root, ".editorconfig"), "root = true\n" + editorConfig);
        return Path.Combine(_root, "src", "Order.cs");
    }

    [Fact(DisplayName = "Deve usar a configuração do usuário quando o .editorconfig não definir indentação")]
    [Trait("Category", "Success")]
    public void Resolve_WithoutIndentProperties_ShouldUseSettings()
    {
        // Arrange
        var file = FileWithEditorConfig("[*.md]\nindent_size = 2\n");
        var settings = UserSettings.Default with { InsertSpaces = false, IndentSize = 3 };

        // Act
        var indentation = Indentation.Resolve(file, settings);

        // Assert
        indentation.ShouldBe(new Indentation(InsertSpaces: false, Size: 3, TabWidth: 3, FromEditorConfig: false));
        indentation.DisplayText.ShouldBe("Tab: 3");
    }

    [Fact(DisplayName = "Deve fazer o .editorconfig vencer a configuração do usuário")]
    [Trait("Category", "Success")]
    public void Resolve_WithEditorConfig_ShouldOverrideSettings()
    {
        // Arrange
        var file = FileWithEditorConfig("[*]\nindent_style = space\nindent_size = 2\n[*.cs]\nindent_size = 4\n");

        // Act
        var indentation = Indentation.Resolve(file, UserSettings.Default with { InsertSpaces = false, IndentSize = 8 });

        // Assert
        indentation.ShouldBe(new Indentation(InsertSpaces: true, Size: 4, TabWidth: 4, FromEditorConfig: true));
        indentation.DisplayText.ShouldBe("Espaços: 4");
    }

    [Fact(DisplayName = "Deve usar tab_width quando indent_size = tab")]
    [Trait("Category", "Success")]
    public void Resolve_IndentSizeTab_ShouldUseTabWidth()
    {
        // Arrange
        var file = FileWithEditorConfig("[*.cs]\nindent_style = tab\nindent_size = tab\ntab_width = 2\n");

        // Act
        var indentation = Indentation.Resolve(file, UserSettings.Default);

        // Assert
        indentation.ShouldBe(new Indentation(InsertSpaces: false, Size: 2, TabWidth: 2, FromEditorConfig: true));
    }

    [Theory(DisplayName = "Deve apagar um nível inteiro de indentação com espaços no Backspace")]
    [InlineData("        ", 4)]
    [InlineData("      ", 2)]
    [InlineData(" ", 1)]
    [Trait("Category", "Success")]
    public void BackspaceLength_OnlySpacesBeforeCaret_ShouldDeleteToPreviousLevel(string lineBeforeCaret, int expected)
    {
        // Arrange
        var indentation = new Indentation(InsertSpaces: true, Size: 4, TabWidth: 4, FromEditorConfig: false);

        // Act
        var length = indentation.BackspaceLength(lineBeforeCaret);

        // Assert
        length.ShouldBe(expected);
    }

    [Theory(DisplayName = "Deve manter o Backspace normal fora de indentação só com espaços")]
    [InlineData("    x", true)]
    [InlineData("\t", true)]
    [InlineData("", true)]
    [InlineData("        ", false)]
    [Trait("Category", "Failed")]
    public void BackspaceLength_NotSpaceIndentation_ShouldBeZero(string lineBeforeCaret, bool insertSpaces)
    {
        // Arrange
        var indentation = new Indentation(insertSpaces, Size: 4, TabWidth: 4, FromEditorConfig: false);

        // Act
        var length = indentation.BackspaceLength(lineBeforeCaret);

        // Assert
        length.ShouldBe(0);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}