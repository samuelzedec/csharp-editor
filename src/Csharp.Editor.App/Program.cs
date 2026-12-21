using Avalonia;

using Csharp.Editor.Protocol.Agent;

namespace Csharp.Editor.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is [AgentBridge.Argument, var pipeName])
            return RunAgentBridge(pipeName);

        Infrastructure.Metrics.MetricsLog.ProcessStart = System.Diagnostics.Stopwatch.GetTimestamp();
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>
    /// Iniciado pelo Claude Code, não pelo usuário: só repassa bytes, sem carregar a UI. Aqui não há UI
    /// thread para travar, e o processo precisa viver até a cópia terminar.
    /// </summary>
    private static int RunAgentBridge(string pipeName)
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        return AgentBridge.RunAsync(pipeName, input, output, CancellationToken.None).GetAwaiter().GetResult();
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .ConfigureFonts(fonts => fonts.AddFontCollection(new Avalonia.Media.Fonts.EmbeddedFontCollection(
                Infrastructure.CodeFonts.CollectionKey,
                new Uri("avares://Csharp.Editor.App/Assets/Fonts/JetBrainsMono", UriKind.Absolute))))
            .LogToTrace();
}