using Csharp.Editor.Core.Text;
using Csharp.Editor.UnitTests.Fakers.Core;

namespace Csharp.Editor.UnitTests.Core.Text;

public sealed class DocumentUriTests
{
    [Fact(DisplayName = "Deve voltar ao mesmo caminho quando criado a partir de um arquivo com espaços")]
    [Trait("Category", "Success")]
    public void FromFilePath_PathWithSpaces_ShouldRoundTrip()
    {
        // Arrange
        var path = DocumentUriFaker.FilePath(new Faker());

        // Act
        var uri = DocumentUri.FromFilePath(path);
        var roundTrip = uri.ToFilePath();

        // Assert
        uri.Value.ShouldStartWith("file:///");
        uri.Value.ShouldNotContain(" ");
        roundTrip.IsSuccess.ShouldBeTrue();
        roundTrip.Value.ShouldBe(Path.GetFullPath(path));
    }

    [Fact(DisplayName = "Deve ser igual ao URI do servidor quando apontar para o mesmo arquivo")]
    [Trait("Category", "Success")]
    public void Parse_ServerUriForSameFile_ShouldEqualFromFilePath()
    {
        // Arrange
        var path = DocumentUriFaker.FilePath(new Faker());
        var fromPath = DocumentUri.FromFilePath(path);

        // Act
        var parsed = DocumentUri.Parse(fromPath.Value);

        // Assert
        parsed.IsSuccess.ShouldBeTrue();
        parsed.Value.ShouldBe(fromPath);
    }

    [Fact(DisplayName = "Deve falhar ao interpretar texto que não é URI absoluto")]
    [Trait("Category", "Failed")]
    public void Parse_RelativeText_ShouldFail()
    {
        // Arrange
        var text = new Faker().Lorem.Word();

        // Act
        var result = DocumentUri.Parse(text);

        // Assert
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(DocumentUriCodes.Invalid);
    }

    [Fact(DisplayName = "Deve falhar ao converter para caminho um URI que não é de arquivo")]
    [Trait("Category", "Failed")]
    public void ToFilePath_NonFileUri_ShouldFail()
    {
        // Arrange
        var uri = DocumentUri.Parse($"roslyn-source-generated://{new Faker().Random.AlphaNumeric(6)}/Gen.cs").Value!;

        // Act
        var result = uri.ToFilePath();

        // Assert
        uri.IsFile.ShouldBeFalse();
        result.IsFailure.ShouldBeTrue();
        result.Error.Code.ShouldBe(DocumentUriCodes.NotFile);
    }
}
