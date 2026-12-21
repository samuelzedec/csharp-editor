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
        indentation.ShouldBe(new Indentation(InsertSpaces: false, Size: 3, TabWidth: 3));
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
        indentation.ShouldBe(new Indentation(InsertSpaces: true, Size: 4, TabWidth: 4, Path.Combine(_root, ".editorconfig")));
        indentation.DisplayText.ShouldBe("Espaços: 4");
    }

    [Fact(DisplayName = "Deve apontar o .editorconfig mais próximo que define a indentação, não o da raiz")]
    [Trait("Category", "Success")]
    public void Resolve_NestedEditorConfig_ShouldReportNearestSource()
    {
        // Arrange
        var file = FileWithEditorConfig("[*]\nindent_style = space\nindent_size = 4\n");
        var nested = Path.Combine(_root, "src", "Sample.Api");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, ".editorconfig"), "[*.cs]\nindent_size = 2\n");
        var apiFile = Path.Combine(nested, "Program.cs");

        // Act
        var api = Indentation.Resolve(apiFile, UserSettings.Default);
        var other = Indentation.Resolve(file, UserSettings.Default);

        // Assert
        api.Size.ShouldBe(2);
        api.DescribeSource(_root).ShouldBe("Definido por src/Sample.Api/.editorconfig");
        other.DescribeSource(_root).ShouldBe("Definido por .editorconfig");
    }

    [Fact(DisplayName = "Deve ignorar .editorconfig mais próximo que não define indentação para o arquivo")]
    [Trait("Category", "Success")]
    public void Resolve_NearestWithoutIndent_ShouldReportParentSource()
    {
        // Arrange
        FileWithEditorConfig("[*.cs]\nindent_size = 3\n");
        var nested = Path.Combine(_root, "src");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, ".editorconfig"), "[*.json]\nindent_size = 2\n[*.cs]\ncharset = utf-8\n");

        // Act
        var indentation = Indentation.Resolve(Path.Combine(nested, "Order.cs"), UserSettings.Default);

        // Assert
        indentation.Size.ShouldBe(3);
        indentation.DescribeSource(_root).ShouldBe("Definido por .editorconfig");
    }

    [Fact(DisplayName = "Deve mostrar que Sample.Api/Program.cs usa 2 espaços do .editorconfig daquela pasta")]
    [Trait("Category", "Success")]
    public void Resolve_SampleApiProgram_ShouldComeFromApiEditorConfig()
    {
        // Arrange
        var solutionRoot = Path.Combine(RepositoryRoot(), "samples", "SampleSolution");
        var program = Path.Combine(solutionRoot, "src", "Sample.Api", "Program.cs");

        // Act
        var indentation = Indentation.Resolve(program, UserSettings.Default);

        // Assert
        indentation.DisplayText.ShouldBe("Espaços: 2");
        indentation.DescribeSource(solutionRoot).ShouldBe("Definido por src/Sample.Api/.editorconfig");
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Csharp.Editor.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }

    [Fact(DisplayName = "Deve descrever a configuração do usuário quando não houver .editorconfig")]
    [Trait("Category", "Failed")]
    public void DescribeSource_FromSettings_ShouldMentionUserSettings() =>
        Indentation.FromSettings(UserSettings.Default).DescribeSource(_root).ShouldBe("Configuração do usuário");

    [Fact(DisplayName = "Deve usar tab_width quando indent_size = tab")]
    [Trait("Category", "Success")]
    public void Resolve_IndentSizeTab_ShouldUseTabWidth()
    {
        // Arrange
        var file = FileWithEditorConfig("[*.cs]\nindent_style = tab\nindent_size = tab\ntab_width = 2\n");

        // Act
        var indentation = Indentation.Resolve(file, UserSettings.Default);

        // Assert
        indentation.ShouldBe(new Indentation(InsertSpaces: false, Size: 2, TabWidth: 2, Path.Combine(_root, ".editorconfig")));
    }

    [Theory(DisplayName = "Deve apagar um nível inteiro de indentação com espaços no Backspace")]
    [InlineData("        ", 4)]
    [InlineData("      ", 2)]
    [InlineData(" ", 1)]
    [Trait("Category", "Success")]
    public void BackspaceLength_OnlySpacesBeforeCaret_ShouldDeleteToPreviousLevel(string lineBeforeCaret, int expected)
    {
        // Arrange
        var indentation = new Indentation(InsertSpaces: true, Size: 4, TabWidth: 4);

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
        var indentation = new Indentation(insertSpaces, Size: 4, TabWidth: 4);

        // Act
        var length = indentation.BackspaceLength(lineBeforeCaret);

        // Assert
        length.ShouldBe(0);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}