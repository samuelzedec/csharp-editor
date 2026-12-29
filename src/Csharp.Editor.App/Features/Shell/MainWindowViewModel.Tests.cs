using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Tests;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Shell;

/// <summary>Comandos e ligações do painel Testes (Fase 1B, E3).</summary>
internal sealed partial class MainWindowViewModel
{
    /// <summary>Abrindo o painel para executar: a execução já descobre, o painel não precisa descobrir antes.</summary>
    private bool _showingTestsForRun;

    private readonly TestMarkersService? _testMarkers;

    private void WireTests()
    {
        Tests.RunAllCommand = _commands.Command(CommandIds.TestsRunAll);
        Tests.RunSelectedCommand = _commands.Command(CommandIds.TestsRunSelected);
        Tests.RunFailedCommand = _commands.Command(CommandIds.TestsRunFailed);
        Tests.RerunLastCommand = _commands.Command(CommandIds.TestsRerunLast);
        Tests.CancelCommand = _commands.Command(CommandIds.TestsCancel);
        Tests.OpenFrameCommand = _commands.Command(CommandIds.TestsOpenLocation);
        Editor.RunTestMarker = _commands.Command(CommandIds.TestsRunMarker);
        Editor.DebugTestMarker = _commands.Command(CommandIds.TestsDebugMarker);
        Tests.DebugSelectedCommand = _commands.Command(CommandIds.TestsDebugSelected);
        Tests.Debugger = DebugPanel;
        Tests.AvailabilityChanged += _commands.RefreshAvailability;
        Tests.NavigateRequested += (path, line) => _ = OpenFileAsync(path, new TextPosition(Math.Max(0, line - 1), 0));
    }

    private void RegisterTestCommands()
    {
        _commands.Register(CommandIds.ViewToggleTests, "Testes", _ =>
        {
            ToolWindows.ToggleTests();
            return Task.CompletedTask;
        }, _ => IsSolutionOpen);

        // Executar com o painel fechado abre o painel, para o resultado aparecer.
        void RegisterRun(string id, string title, Func<Task> run, Func<bool> canExecute) =>
            _commands.Register(id, title, _ =>
            {
                ShowTestsForRun();
                return run();
            }, _ => IsSolutionOpen && canExecute());

        RegisterRun(CommandIds.TestsRunAll, "Executar todos os testes", Tests.RunAllAsync, () => Tests.CanRun);
        RegisterRun(CommandIds.TestsRunSelected, "Executar testes selecionados", Tests.RunSelectedAsync, () => Tests.CanRunSelected);
        RegisterRun(CommandIds.TestsRunFailed, "Executar testes que falharam", Tests.RunFailedAsync, () => Tests.CanRunFailed);
        RegisterRun(CommandIds.TestsRerunLast, "Repetir última execução de testes", Tests.RerunLastAsync, () => Tests.CanRerunLast);
        RegisterRun(CommandIds.TestsRunAtCursor, "Executar o teste do cursor", () => MarkerAtCursor() is { } marker ? Tests.RunMarkerAsync(marker) : Task.CompletedTask, () => Tests.CanRun && MarkerAtCursor() is not null);
        _commands.Register(
            CommandIds.TestsRunMarker,
            "Executar os testes do marcador",
            parameter =>
            {
                if (parameter is not TestMarker marker)
                    return Task.CompletedTask;

                ShowTestsForRun();
                return Tests.RunMarkerAsync(marker);
            },
            parameter => parameter is TestMarker && IsSolutionOpen && Tests.CanRun);
        // Depurar teste (Fase 1E, E3): o processo de teste abre no painel Depurar, um projeto por vez.
        bool CanDebugTests() => Tests.CanRun && DebugPanel.IsIdle;
        RegisterRun(CommandIds.TestsDebugSelected, "Depurar testes selecionados", Tests.DebugSelectedAsync, () => CanDebugTests() && Tests.CanRunSelected);
        RegisterRun(CommandIds.TestsDebugAtCursor, "Depurar o teste do cursor", () => MarkerAtCursor() is { } marker ? Tests.DebugMarkerAsync(marker) : Task.CompletedTask, () => CanDebugTests() && MarkerAtCursor() is not null);
        _commands.Register(
            CommandIds.TestsDebugMarker,
            "Depurar os testes do marcador",
            parameter =>
            {
                if (parameter is not TestMarker marker)
                    return Task.CompletedTask;

                ShowTestsForRun();
                return Tests.DebugMarkerAsync(marker);
            },
            parameter => parameter is TestMarker && IsSolutionOpen && CanDebugTests());
        _commands.Register(CommandIds.TestsCancel, "Cancelar execução de testes", _ =>
        {
            Tests.Cancel();
            return Task.CompletedTask;
        }, _ => Tests.CanCancel);
        _commands.Register(
            CommandIds.TestsOpenLocation,
            "Abrir linha do stack trace",
            parameter =>
            {
                if (parameter is StackFrameLine frame)
                    Tests.OpenFrame(frame);

                return Task.CompletedTask;
            },
            parameter => parameter is StackFrameLine { IsLink: true } && IsSolutionOpen);
    }

    private void ShowTestsForRun()
    {
        _showingTestsForRun = true;
        try
        {
            ToolWindows.ShowTests();
        }
        finally
        {
            _showingTestsForRun = false;
        }
    }

    /// <summary>
    /// Marcador do cursor na aba ativa: o método de teste mais próximo acima do cursor e, sem método, a
    /// classe. A lente marca só o nome, então um método comum logo abaixo de um teste conta como o teste.
    /// </summary>
    internal TestMarker? MarkerAtCursor()
    {
        if (Editor.ActiveTab is not { Review: null } tab || tab.TestMarkers.Count == 0)
            return null;

        var line = tab.Caret.Line + 1;
        var above = tab.TestMarkers.Where(marker => marker.Line is { } markerLine && markerLine <= line).ToList();
        return above.LastOrDefault(marker => !marker.IsClass)
            ?? above.LastOrDefault(marker => marker.IsClass)
            ?? tab.TestMarkers.FirstOrDefault(marker => marker.IsClass);
    }
}