using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Terminal.Emulation;
using Csharp.Editor.Terminal.Input;
using Csharp.Editor.Terminal.Sessions;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>
/// Painel do terminal integrado (Fase 1C, E3): uma sessão de shell na raiz da solução. O shell só
/// abre quando o painel está visível e a view já informou o tamanho real (<see cref="ViewportChanged"/>),
/// para o programa nunca ver uma largura diferente da desenhada.
/// </summary>
internal sealed partial class TerminalPanelViewModel(ITerminalLauncher launcher, IUiDispatcher ui, ILogger<TerminalPanelViewModel> logger) : ObservableObject
{
    private (int Columns, int Rows)? _viewport;
    private bool _wanted;
    private bool _starting;

    [ObservableProperty]
    public partial ITerminalSession? Session { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "Terminal";

    /// <summary>Aviso de shell encerrado ou de falha ao abrir; <c>null</c> com o shell rodando.</summary>
    [ObservableProperty]
    public partial string? Notice { get; private set; }

    [ObservableProperty]
    public partial string FontFamily { get; set; } = Settings.UserSettings.DefaultFontFamily;

    [ObservableProperty]
    public partial double FontSize { get; set; } = 13;

    /// <summary>Seleção com o mouse (posições absolutas na grade), mantida pela view.</summary>
    public (TerminalPosition Start, TerminalPosition End)? Selection { get; set; }

    /// <summary>Botão Reiniciar do aviso (comando <c>terminal.restart</c>).</summary>
    public System.Windows.Input.ICommand? Restart { get; set; }

    /// <summary>Raiz da solução ou pasta aberta; o shell começa ali.</summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>Última abertura pedida (os testes aguardam por ela).</summary>
    public Task Starting { get; private set; } = Task.CompletedTask;

    /// <summary>A view deve pegar o foco do teclado.</summary>
    public event Action? FocusRequested;

    public bool HasSelection => Selection is { } selection && selection.Start != selection.End;

    /// <summary>Painel ficou visível: abre o shell (se ainda não há um) e pede o foco.</summary>
    public void Show()
    {
        _wanted = true;
        StartIfReady();
        FocusRequested?.Invoke();
    }

    /// <summary>A view mediu quantas colunas e linhas cabem; repassa ao shell ou abre o primeiro.</summary>
    public void ViewportChanged(int columns, int rows)
    {
        if (columns < 2 || rows < 1)
            return;

        _viewport = (columns, rows);
        if (Session is { } session)
            session.Resize(columns, rows);
        else
            StartIfReady();
    }

    private void StartIfReady()
    {
        if (!_wanted || _starting || Session is not null || _viewport is not { } size || Notice is not null)
            return;

        _starting = true;
        Starting = StartAsync(size.Columns, size.Rows);
    }

    private async Task StartAsync(int columns, int rows)
    {
        try
        {
            var directory = WorkingDirectory is { } root && Directory.Exists(root)
                ? root
                : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var started = await launcher.StartAsync(new TerminalStartOptions { WorkingDirectory = directory, Columns = columns, Rows = rows }, CancellationToken.None);
            if (started.IsFailure)
            {
                LogStartFailed(logger, directory, started.Error.Message);
                Notice = started.Error.Message;
                return;
            }

            var session = started.Value;
            session.Exited += code => ui.Post(() => OnExited(session, code));
            session.Emulator.TitleChanged += title => ui.Post(() =>
            {
                if (ReferenceEquals(Session, session))
                    Title = string.IsNullOrWhiteSpace(title) ? session.ShellName : title;
            });
            Title = session.ShellName;
            Session = session;
            if (_viewport is { } current && current != (columns, rows))
                session.Resize(current.Columns, current.Rows);
        }
        finally
        {
            _starting = false;
        }
    }

    private void OnExited(ITerminalSession session, int? code)
    {
        if (!ReferenceEquals(Session, session))
            return;

        Notice = code is { } value ? $"O shell terminou (código {value})." : "O shell terminou.";
    }

    /// <summary>Encerra o shell atual e abre outro no mesmo tamanho.</summary>
    public async Task RestartAsync()
    {
        await CloseAsync();
        Notice = null;
        _wanted = true;
        StartIfReady();
        await Starting;
        FocusRequested?.Invoke();
    }

    /// <summary>Fecha o shell e a árvore de processos dele (fechar a solução ou sair).</summary>
    public async Task CloseAsync()
    {
        _wanted = false;
        await Starting;
        var session = Session;
        Session = null;
        Selection = null;
        Title = "Terminal";
        Notice = null;
        if (session is not null)
            await session.DisposeAsync();
    }

    /// <summary>Bytes do teclado: vão ao shell e apagam a seleção.</summary>
    public void Send(ReadOnlySpan<byte> data)
    {
        if (Session is not { HasExited: false } session)
            return;

        Selection = null;
        session.Write(data);
    }

    public string? SelectedText()
    {
        if (Session is not { } session || Selection is not { } selection || !HasSelection)
            return null;

        lock (session.SyncRoot)
            return session.Emulator.GetText(selection.Start, selection.End);
    }

    public async Task CopyAsync(IClipboardText clipboard)
    {
        if (SelectedText() is { Length: > 0 } text)
            await clipboard.SetTextAsync(text);
    }

    public async Task PasteAsync(IClipboardText clipboard)
    {
        if (Session is not { HasExited: false } session || await clipboard.GetTextAsync() is not { Length: > 0 } text)
            return;

        bool bracketed;
        lock (session.SyncRoot)
            bracketed = session.Emulator.BracketedPaste;

        Send(TerminalKeyEncoder.EncodePaste(text, bracketed));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Falha ao abrir o terminal em {Directory}: {Reason}")]
    private static partial void LogStartFailed(ILogger logger, string directory, string reason);
}