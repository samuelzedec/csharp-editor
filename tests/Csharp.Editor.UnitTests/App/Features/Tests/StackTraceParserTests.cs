using Csharp.Editor.App.Features.Tests;

namespace Csharp.Editor.UnitTests.App.Features.Tests;

public sealed class StackTraceParserTests
{
    [Fact(DisplayName = "Deve reconhecer arquivo e linha em inglês e em pt-br")]
    [Trait("Category", "Success")]
    public void Parse_ShouldRecognizeLocations()
    {
        // Arrange
        const string trace = "   at A.B() in /src/A.cs:line 12\r\n   em C.D() na /src/C.cs:linha 7\n";

        // Act
        var frames = StackTraceParser.Parse(trace);

        // Assert
        frames.Select(frame => (frame.FilePath, frame.Line)).ShouldBe([("/src/A.cs", 12), ("/src/C.cs", 7)]);
        frames[0].Text.ShouldBe("   at A.B() in /src/A.cs:line 12");
    }

    [Fact(DisplayName = "Não deve virar link linha sem arquivo ou com caminho relativo")]
    [Trait("Category", "Failed")]
    public void Parse_WithoutAbsolutePath_ShouldNotLink()
    {
        // Arrange
        const string trace = "   at System.Linq.Enumerable.First()\n   at A.B() in A.cs:line 3";

        // Act
        var frames = StackTraceParser.Parse(trace);

        // Assert
        frames.Count.ShouldBe(2);
        frames.ShouldAllBe(frame => !frame.IsLink);
    }

    [Fact(DisplayName = "Deve devolver lista vazia sem stack trace")]
    [Trait("Category", "Success")]
    public void Parse_Empty_ShouldReturnEmpty() => StackTraceParser.Parse(null).ShouldBeEmpty();
}