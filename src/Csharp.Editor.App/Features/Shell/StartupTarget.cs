using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Features.Welcome;

namespace Csharp.Editor.App.Features.Shell;

/// <summary>
/// O que abrir ao iniciar: a solução da linha de comando; senão, com "Reabrir última solução", o
/// primeiro recente que ainda existe; senão, a tela inicial (<see cref="Path"/> nulo).
/// </summary>
internal sealed record StartupTarget(string? Path, string? Notice)
{
    public static readonly StartupTarget WelcomeScreen = new(null, null);

    /// <param name="exists">Consulta ao disco; chamar fora da UI thread.</param>
    public static StartupTarget Resolve(
        string? commandLinePath,
        StartupBehavior behavior,
        IReadOnlyList<RecentSolution> recents,
        Func<string, bool> exists)
    {
        if (!string.IsNullOrWhiteSpace(commandLinePath))
            return new StartupTarget(commandLinePath, null);

        if (behavior != StartupBehavior.ReopenLastSolution || recents is not [var last, ..])
            return WelcomeScreen;

        return exists(last.Path)
            ? new StartupTarget(last.Path, null)
            : new StartupTarget(null, $"A última solução não foi encontrada: {last.Path}");
    }
}