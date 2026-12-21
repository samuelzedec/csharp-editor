using Avalonia;

namespace Csharp.Editor.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        Infrastructure.Metrics.MetricsLog.ProcessStart = System.Diagnostics.Stopwatch.GetTimestamp();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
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