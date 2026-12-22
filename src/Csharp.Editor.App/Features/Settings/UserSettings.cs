using System.Text.Json.Serialization;

using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.App.Features.Markdown;

namespace Csharp.Editor.App.Features.Settings;

/// <summary>Como desenhar espaços e tabs: nunca, sempre ou só dentro da seleção (estilo Rider).</summary>
internal enum WhitespaceMode
{
    Off,
    Always,
    Selection,
}

/// <summary>O que a IDE abre quando iniciada sem solução na linha de comando.</summary>
internal enum StartupBehavior
{
    WelcomeScreen,
    ReopenLastSolution,
}

/// <summary>Configurações do usuário salvas em <c>settings.json</c>; campos ausentes ficam no padrão.</summary>
internal sealed record UserSettings
{
    public const string DefaultFontFamily = "JetBrains Mono, Cascadia Code, Menlo, Consolas, DejaVu Sans Mono, monospace";

    public static readonly UserSettings Default = new();

    public bool InsertSpaces { get; init; } = true;
    public int IndentSize { get; init; } = 4;
    public WhitespaceMode Whitespace { get; init; } = WhitespaceMode.Always;
    public bool ShowLineNumbers { get; init; } = true;
    public bool HighlightCurrentLine { get; init; } = true;
    public bool WordWrap { get; init; }

    /// <summary>Formata arquivos C# pelo servidor antes de salvar.</summary>
    public bool FormatOnSave { get; init; }
    public string FontFamily { get; init; } = DefaultFontFamily;
    public double FontSize { get; init; } = 13;
    public bool Ligatures { get; init; } = true;
    public string? TerminalApplication { get; init; }
    public FolderClickMode FolderClickMode { get; init; } = FolderClickMode.SingleClick;
    public StartupBehavior OnStartup { get; init; } = StartupBehavior.WelcomeScreen;

    /// <summary>
    /// Comandos de outras contas do Claude, além do <c>claude</c> e dos scripts <c>claude-*</c> que a IDE
    /// encontra sozinha (ADR-0018).
    /// </summary>
    public TextList ClaudeAccounts { get; init; } = TextList.Empty;

    /// <summary>Último modo escolhido numa aba Markdown; vale para as próximas que abrirem.</summary>
    public MarkdownMode MarkdownMode { get; init; } = MarkdownMode.Split;

    /// <summary>Corrige valores fora da faixa (arquivo editado à mão) em vez de rejeitar o arquivo.</summary>
    public UserSettings Normalize() => this with
    {
        IndentSize = Math.Clamp(IndentSize, 1, 16),
        FontSize = Math.Clamp(double.IsFinite(FontSize) ? FontSize : 13, 8, 40),
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? DefaultFontFamily : FontFamily.Trim(),
        TerminalApplication = string.IsNullOrWhiteSpace(TerminalApplication) ? null : TerminalApplication.Trim(),
        ClaudeAccounts = new TextList((ClaudeAccounts ?? TextList.Empty).Select(command => command?.Trim()).OfType<string>().Where(command => command.Length > 0).Distinct(StringComparer.Ordinal)),
        Whitespace = Enum.IsDefined(Whitespace) ? Whitespace : WhitespaceMode.Always,
        FolderClickMode = Enum.IsDefined(FolderClickMode) ? FolderClickMode : FolderClickMode.SingleClick,
        OnStartup = Enum.IsDefined(OnStartup) ? OnStartup : StartupBehavior.WelcomeScreen,
        MarkdownMode = Enum.IsDefined(MarkdownMode) ? MarkdownMode : MarkdownMode.Split,
    };
}

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(UserSettings))]
internal sealed partial class UserSettingsJsonContext : JsonSerializerContext;