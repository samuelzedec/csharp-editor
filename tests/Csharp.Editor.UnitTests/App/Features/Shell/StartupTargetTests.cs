using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Features.Shell;
using Csharp.Editor.App.Features.Welcome;

namespace Csharp.Editor.UnitTests.App.Features.Shell;

public sealed class StartupTargetTests
{
    private static readonly IReadOnlyList<RecentSolution> Recents =
    [
        new("/repos/ultima/Ultima.slnx", "Ultima", DateTimeOffset.UnixEpoch.AddDays(2)),
        new("/repos/antiga/Antiga.sln", "Antiga", DateTimeOffset.UnixEpoch),
    ];

    [Theory(DisplayName = "Deve abrir a tela inicial sem argumento quando o padrão estiver ativo ou não houver recentes")]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [Trait("Category", "Success")]
    public void Resolve_WithoutArgument_ShouldOpenWelcomeScreen(bool reopenLast, bool hasRecents)
    {
        // Arrange
        var behavior = reopenLast ? StartupBehavior.ReopenLastSolution : StartupBehavior.WelcomeScreen;

        // Act
        var target = StartupTarget.Resolve(null, behavior, hasRecents ? Recents : [], _ => true);

        // Assert
        target.ShouldBe(StartupTarget.WelcomeScreen);
    }

    [Fact(DisplayName = "Deve abrir a solução da linha de comando, mesmo com reabrir a última ativo")]
    [Trait("Category", "Success")]
    public void Resolve_WithArgument_ShouldPreferCommandLine()
    {
        // Act
        var target = StartupTarget.Resolve("/tmp/Outra.slnx", StartupBehavior.ReopenLastSolution, Recents, _ => true);

        // Assert
        target.ShouldBe(new StartupTarget("/tmp/Outra.slnx", null));
    }

    [Fact(DisplayName = "Deve reabrir o recente mais novo quando configurado e o arquivo existir")]
    [Trait("Category", "Success")]
    public void Resolve_ReopenLast_ShouldOpenMostRecent()
    {
        // Act
        var target = StartupTarget.Resolve(null, StartupBehavior.ReopenLastSolution, Recents, _ => true);

        // Assert
        target.ShouldBe(new StartupTarget("/repos/ultima/Ultima.slnx", null));
    }

    [Fact(DisplayName = "Deve ficar na tela inicial com aviso quando a última solução não existir mais")]
    [Trait("Category", "Failed")]
    public void Resolve_ReopenLastMissing_ShouldShowNotice()
    {
        // Act
        var target = StartupTarget.Resolve(null, StartupBehavior.ReopenLastSolution, Recents, _ => false);

        // Assert
        target.Path.ShouldBeNull();
        target.Notice.ShouldBe("A última solução não foi encontrada: /repos/ultima/Ultima.slnx");
    }
}