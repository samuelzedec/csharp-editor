using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Editor;

namespace Csharp.Editor.App.Features.Settings;

/// <summary>Seções do painel de configurações que podem ser abertas diretamente.</summary>
internal enum SettingsSection
{
    General,
    Editor,
}

/// <summary>Opção de ComboBox: o texto exibido vem de <see cref="ToString"/>.</summary>
internal sealed record Choice<T>(T Value, string Title)
{
    public override string ToString() => Title;
}

/// <summary>
/// Painel de configurações básicas: cada campo vale na hora e é salvo em <c>settings.json</c>.
/// Campos de indentação mostram "Definido pelo .editorconfig" quando o arquivo atual tem um.
/// </summary>
internal sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly EditorWorkspaceViewModel? _editor;
    private bool _loading;

    public SettingsViewModel(SettingsService settings, EditorWorkspaceViewModel? editor = null)
    {
        _settings = settings;
        _editor = editor;
        Load(settings.Current);
        settings.Changed += Load;
        if (editor is not null)
            editor.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(EditorWorkspaceViewModel.ActiveTab))
                    OnPropertyChanged(nameof(IndentationNotice));
            };
    }

    public IReadOnlyList<Choice<WhitespaceMode>> WhitespaceModes { get; } =
    [
        new(WhitespaceMode.Off, "Nunca"),
        new(WhitespaceMode.Always, "Sempre"),
        new(WhitespaceMode.Selection, "Só na seleção"),
    ];

    public IReadOnlyList<Choice<Explorer.FolderClickMode>> FolderClickModes { get; } =
    [
        new(Explorer.FolderClickMode.SingleClick, "Um clique"),
        new(Explorer.FolderClickMode.DoubleClick, "Dois cliques"),
    ];

    public IReadOnlyList<Choice<StartupBehavior>> StartupBehaviors { get; } =
    [
        new(StartupBehavior.WelcomeScreen, "Tela inicial"),
        new(StartupBehavior.ReopenLastSolution, "Reabrir última solução"),
    ];

    [ObservableProperty]
    public partial Choice<StartupBehavior>? OnStartup { get; set; }

    [ObservableProperty]
    public partial bool InsertSpaces { get; set; }

    [ObservableProperty]
    public partial decimal IndentSize { get; set; }

    [ObservableProperty]
    public partial Choice<WhitespaceMode>? Whitespace { get; set; }

    [ObservableProperty]
    public partial bool ShowLineNumbers { get; set; }

    [ObservableProperty]
    public partial bool HighlightCurrentLine { get; set; }

    [ObservableProperty]
    public partial bool WordWrap { get; set; }

    [ObservableProperty]
    public partial bool FormatOnSave { get; set; }

    [ObservableProperty]
    public partial string FontFamily { get; set; } = string.Empty;

    [ObservableProperty]
    public partial decimal FontSize { get; set; }

    [ObservableProperty]
    public partial bool Ligatures { get; set; }

    [ObservableProperty]
    public partial string? TerminalApplication { get; set; }

    [ObservableProperty]
    public partial Choice<Explorer.FolderClickMode>? FolderClickMode { get; set; }

    /// <summary>Um comando por linha: caminho do executável ou script de cada conta extra do Claude.</summary>
    [ObservableProperty]
    public partial string ClaudeAccounts { get; set; } = string.Empty;

    /// <summary>
    /// Indentação efetiva do arquivo atual e de onde ela vem (<c>.editorconfig</c> ou configuração do
    /// usuário); nulo sem arquivo aberto.
    /// </summary>
    public string? IndentationNotice => _editor?.ActiveTab is { } tab
        ? $"{tab.Title}: {tab.Indentation.DisplayText} · {tab.Indentation.DescribeSource(RootDirectory)}"
        : null;

    /// <summary>Raiz da solução aberta, para mostrar o caminho do <c>.editorconfig</c> relativo a ela.</summary>
    public string? RootDirectory
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged(nameof(IndentationNotice));
        }
    }

    /// <summary>Seção que o painel deve mostrar ao abrir (ex.: Editor, a partir da status bar).</summary>
    public SettingsSection PendingSection { get; private set; }

    /// <summary>Pedido de rolar até uma seção, para o painel já aberto.</summary>
    public event Action<SettingsSection>? SectionRequested;

    public void RequestSection(SettingsSection section)
    {
        PendingSection = section;
        SectionRequested?.Invoke(section);
    }

    public string SettingsFilePath => _settings.FilePath;

    private void Load(UserSettings settings)
    {
        _loading = true;
        try
        {
            InsertSpaces = settings.InsertSpaces;
            IndentSize = settings.IndentSize;
            Whitespace = WhitespaceModes.First(choice => choice.Value == settings.Whitespace);
            ShowLineNumbers = settings.ShowLineNumbers;
            HighlightCurrentLine = settings.HighlightCurrentLine;
            WordWrap = settings.WordWrap;
            FormatOnSave = settings.FormatOnSave;
            FontFamily = settings.FontFamily;
            FontSize = (decimal)settings.FontSize;
            Ligatures = settings.Ligatures;
            TerminalApplication = settings.TerminalApplication;
            ClaudeAccounts = string.Join('\n', settings.ClaudeAccounts);
            FolderClickMode = FolderClickModes.First(choice => choice.Value == settings.FolderClickMode);
            OnStartup = StartupBehaviors.First(choice => choice.Value == settings.OnStartup);
        }
        finally
        {
            _loading = false;
        }

        OnPropertyChanged(nameof(IndentationNotice));
    }

    /// <summary>Monta as configurações a partir dos campos atuais.</summary>
    public UserSettings ToSettings(UserSettings current) => current with
    {
        InsertSpaces = InsertSpaces,
        IndentSize = (int)IndentSize,
        Whitespace = Whitespace?.Value ?? current.Whitespace,
        ShowLineNumbers = ShowLineNumbers,
        HighlightCurrentLine = HighlightCurrentLine,
        WordWrap = WordWrap,
        FormatOnSave = FormatOnSave,
        FontFamily = FontFamily,
        FontSize = (double)FontSize,
        Ligatures = Ligatures,
        TerminalApplication = TerminalApplication,
        ClaudeAccounts = new TextList(ClaudeAccounts.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
        FolderClickMode = FolderClickMode?.Value ?? current.FolderClickMode,
        OnStartup = OnStartup?.Value ?? current.OnStartup,
    };

    /// <summary>Última gravação disparada (os testes aguardam por ela).</summary>
    public Task Saving { get; private set; } = Task.CompletedTask;

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading || e.PropertyName is nameof(IndentationNotice) or nameof(Saving) or nameof(RootDirectory))
            return;

        Saving = _settings.UpdateAsync(ToSettings, CancellationToken.None);
    }
}