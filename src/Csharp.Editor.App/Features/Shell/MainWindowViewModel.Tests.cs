using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Tests;
using Csharp.Editor.Core.Text;

namespace Csharp.Editor.App.Features.Shell;

/// <summary>Comandos e ligações do painel Testes (Fase 1B, E3).</summary>
internal sealed partial class MainWindowViewModel
{
    /// <summary>Abrindo o painel para executar: a execução já descobre, o painel não precisa descobrir antes.</summary>
    private bool _showingTestsForRun;

    private void WireTests()
    {
        Tests.RunAllCommand = _commands.Command(CommandIds.TestsRunAll);
        Tests.RunSelectedCommand = _commands.Command(CommandIds.TestsRunSelected);
        Tests.RunFailedCommand = _commands.Command(CommandIds.TestsRunFailed);
        Tests.RerunLastCommand = _commands.Command(CommandIds.TestsRerunLast);
        Tests.CancelCommand = _commands.Command(CommandIds.TestsCancel);
        Tests.OpenFrameCommand = _commands.Command(CommandIds.TestsOpenLocation);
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
                _showingTestsForRun = true;
                try
                {
                    ToolWindows.ShowTests();
                }
                finally
                {
                    _showingTestsForRun = false;
                }

                return run();
            }, _ => IsSolutionOpen && canExecute());

        RegisterRun(CommandIds.TestsRunAll, "Executar todos os testes", Tests.RunAllAsync, () => Tests.CanRun);
        RegisterRun(CommandIds.TestsRunSelected, "Executar testes selecionados", Tests.RunSelectedAsync, () => Tests.CanRunSelected);
        RegisterRun(CommandIds.TestsRunFailed, "Executar testes que falharam", Tests.RunFailedAsync, () => Tests.CanRunFailed);
        RegisterRun(CommandIds.TestsRerunLast, "Repetir última execução de testes", Tests.RerunLastAsync, () => Tests.CanRerunLast);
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
}