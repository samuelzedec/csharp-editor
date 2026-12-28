using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.Terminal.Emulation;
using Csharp.Editor.Terminal.Input;
using Csharp.Editor.Terminal.Sessions;

using Microsoft.Extensions.Logging;

namespace Csharp.Editor.App.Features.Terminal;

/// <summary>Programa aberto no PTY no lugar do shell: caminho, argumentos, variáveis somadas e nome curto.</summary>
internal sealed record TerminalProgram(string Path, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string>? Environment, string Name);

/// <summary>
/// Um terminal (Fase 1C, E3): um shell na raiz da solução. O shell só abre depois de
/// <see cref="Show"/> e quando a view já informou o tamanho real (<see cref="ViewportChanged"/>),
/// para o programa nunca ver uma largura diferente da desenhada.
/// </summary>
internal sealed partial class TerminalInstanceViewModel(ITerminalLauncher launcher, IUiDispatcher ui, ILogger logger) : ObservableObject
{
    private (int Columns, int Rows)? _viewport;
    private bool _wanted;
    private bool _starting;

    [ObservableProperty]
    public partial ITerminalSession? Session { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    public partial string Title { get; private set; } = "Terminal";

    /// <summary>Nome dado pelo usuário; sem ele, o título do shell (ou o que o programa mandou por OSC).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayTitle))]
    public partial string? CustomTitle { get; set; }

    public string DisplayTitle => CustomTitle ?? Title;

    /// <summary>Terminal focado do painel (destacado na barra de abas).</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial bool IsRenaming { get; private set; }

    [ObservableProperty]
    public partial string RenameText { get; set; } = string.Empty;

    /// <summary>Botões do chip na barra de abas (selecionar e fechar este terminal).</summary>
    [ObservableProperty]
    public partial System.Windows.Input.ICommand? Select { get; set; }

    [ObservableProperty]
    public partial System.Windows.Input.ICommand? Close { get; set; }

    /// <summary>Comando do registro para o Mod+clique num link (parâmetro: o <c>TerminalLink</c>).</summary>
    public System.Windows.Input.ICommand? OpenLink { get; set; }

    public TerminalLinkResolver? Links { get; set; }

    public void BeginRename()
    {
        RenameText = DisplayTitle;
        IsRenaming = true;
    }

    /// <summary>Nome vazio volta ao título automático.</summary>
    public void ConfirmRename()
    {
        if (!IsRenaming)
            return;

        CustomTitle = string.IsNullOrWhiteSpace(RenameText) ? null : RenameText.Trim();
        IsRenaming = false;
    }

    public void CancelRename() => IsRenaming = false;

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
    [ObservableProperty]
    public partial System.Windows.Input.ICommand? Restart { get; set; }

    /// <summary>Raiz da solução ou pasta aberta; o shell começa ali.</summary>
    public string? WorkingDirectory { get; set; }

    /// <summary>
    /// Programa no lugar do shell (o <c>dotnet run</c> do painel Executar); <c>null</c> abre o shell do
    /// sistema.
    /// </summary>
    public TerminalProgram? Program { get; set; }

    /// <summary>Contexto de atalhos da view (terminal ou painel Executar).</summary>
    public string FocusContext { get; init; } = Commands.CommandContexts.Terminal;

    /// <summary>Texto do botão do aviso de saída: reiniciar o shell ou repetir a execução.</summary>
    [ObservableProperty]
    public partial string RestartLabel { get; set; } = "Reiniciar";

    /// <summary>O processo saiu (na UI thread), com o código quando conhecido.</summary>
    public event Action<int?>? ProcessExited;

    /// <summary>Encerra a árvore de processos e mantém a saída na tela (Parar do painel Executar).</summary>
    public Task StopAsync() => Session is { HasExited: false } session ? session.TerminateAsync() : Task.CompletedTask;

    /// <summary>Última abertura pedida (os testes aguardam por ela).</summary>
    public Task Starting { get; private set; } = Task.CompletedTask;

    private TaskCompletionSource<ITerminalSession?> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// Completa quando o processo abre (com a sessão) ou falha (com <c>null</c>). O debugger espera por ele
    /// para anexar ao pid do programa que pediu para rodar no terminal.
    /// </summary>
    public Task<ITerminalSession?> WhenStarted => _started.Task;

    /// <summary>A view deve pegar o foco do teclado.</summary>
    public event Action? FocusRequested;

    /// <summary>A view deste terminal ganhou o foco (vira o terminal ativo do painel).</summary>
    public event Action<TerminalInstanceViewModel>? Focused;

    public void NotifyFocused() => Focused?.Invoke(this);

    private bool _focusPending;

    /// <summary>Pede o foco; sem view ligada ainda (aba nova), o pedido espera por ela.</summary>
    public void RequestFocus()
    {
        if (FocusRequested is null)
            _focusPending = true;
        else
            FocusRequested.Invoke();
    }

    /// <summary>A view acabou de se ligar: devolve se havia um pedido de foco esperando.</summary>
    public bool TakePendingFocus()
    {
        var pending = _focusPending;
        _focusPending = false;
        return pending;
    }

    public bool HasSelection => Selection is { } selection && selection.Start != selection.End;

    /// <summary>Painel ficou visível: abre o shell (se ainda não há um) e pede o foco.</summary>
    public void Show()
    {
        _wanted = true;
        StartIfReady();
        RequestFocus();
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
            var started = await launcher.StartAsync(
                new TerminalStartOptions
                {
                    WorkingDirectory = directory,
                    Columns = columns,
                    Rows = rows,
                    Shell = Program?.Path,
                    Arguments = Program?.Arguments,
                    Environment = Program?.Environment,
                },
                CancellationToken.None);
            if (started.IsFailure)
            {
                LogStartFailed(logger, directory, started.Error.Message);
                Notice = started.Error.Message;
                _started.TrySetResult(null);
                ProcessExited?.Invoke(null);
                return;
            }

            var session = started.Value;
            session.Exited += code => ui.Post(() => OnExited(session, code));
            session.Emulator.TitleChanged += title => ui.Post(() =>
            {
                if (ReferenceEquals(Session, session) && Program is null)
                    Title = string.IsNullOrWhiteSpace(title) ? session.ShellName : title;
            });
            Title = Program?.Name ?? session.ShellName;
            Session = session;
            if (_viewport is { } current && current != (columns, rows))
                session.Resize(current.Columns, current.Rows);

            _started.TrySetResult(session);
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

        var subject = Program is null ? "O shell" : "O processo";
        Notice = code is { } value ? $"{subject} terminou (código {value})." : $"{subject} terminou.";
        ProcessExited?.Invoke(code);
    }

    /// <summary>Encerra o shell atual e abre outro no mesmo tamanho.</summary>
    public async Task RestartAsync()
    {
        await CloseAsync();
        Notice = null;
        _wanted = true;
        StartIfReady();
        await Starting;
        RequestFocus();
    }

    /// <summary>Fecha o shell e a árvore de processos dele (fechar a solução ou sair).</summary>
    public async Task CloseAsync()
    {
        _wanted = false;
        await Starting;
        _started.TrySetResult(null);
        _started = new TaskCompletionSource<ITerminalSession?>(TaskCreationOptions.RunContinuationsAsynchronously);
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