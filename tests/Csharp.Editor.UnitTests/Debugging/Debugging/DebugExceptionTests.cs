using Csharp.Editor.Debugging.Debugging;

namespace Csharp.Editor.UnitTests.Debugging.Debugging;

public sealed class DebugExceptionTests
{
    private static DebugException With(string? stackTrace) => new("CLR/System.Exception", null, "System.Exception", "falhou", stackTrace);

    [Fact(DisplayName = "Deve achar onde a exceção foi lançada no primeiro quadro com arquivo")]
    [Trait("Category", "Success")]
    public void ThrowSite_StackWithSource_ShouldReturnFirstFileAndLine()
    {
        // Arrange
        var exception = With("""
               at System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw()
               at Program.<Main>$(String[] args) in /s/src/Hello.Console/Program.cs:line 19
               at Other.Run() in /s/src/Other.cs:line 3
            """);

        // Act
        var site = exception.ThrowSite;

        // Assert
        site.ShouldBe(new SourceLocation("/s/src/Hello.Console/Program.cs", 19));
    }

    [Theory(DisplayName = "Deve aceitar a palavra de linha em outra cultura e caminhos do Windows")]
    [Trait("Category", "Success")]
    [InlineData(@"   em Program.Main() na C:\src\App\Program.cs:linha 7", @"C:\src\App\Program.cs", 7)]
    [InlineData("   at A.B() in /tmp/with space/File.cs:line 42\r", "/tmp/with space/File.cs", 42)]
    public void ThrowSite_OtherFormats_ShouldReturnLocation(string stackTrace, string path, int line)
    {
        // Act
        var site = With(stackTrace).ThrowSite;

        // Assert
        site.ShouldBe(new SourceLocation(path, line));
    }

    [Theory(DisplayName = "Deve ficar sem local quando a pilha não tem arquivo")]
    [Trait("Category", "Failed")]
    [InlineData(null)]
    [InlineData("   at System.Threading.Tasks.Task.Wait()")]
    public void ThrowSite_NoSource_ShouldBeNull(string? stackTrace)
    {
        // Act
        var site = With(stackTrace).ThrowSite;

        // Assert
        site.ShouldBeNull();
    }
}