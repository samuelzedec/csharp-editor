using Avalonia.Media;

using TextMateSharp.Grammars;
using TextMateSharp.Internal.Themes.Reader;
using TextMateSharp.Internal.Types;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>
/// Gramáticas TextMate embutidas no TextMateSharp com o tema de código próprio
/// (<c>Theme/csharp-editor-dark.json</c>, recurso embutido) no lugar dos temas do VS Code.
/// </summary>
internal sealed class EditorTheme : IRegistryOptions
{
    public const string ResourceName = "Csharp.Editor.App.Theme.csharp-editor-dark.json";

    private readonly RegistryOptions _grammars = new(ThemeName.DarkPlus);
    private readonly IRawTheme _theme;

    public EditorTheme()
    {
        using var stream = typeof(EditorTheme).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Recurso {ResourceName} não encontrado.");
        using var reader = new StreamReader(stream);
        _theme = ThemeReader.ReadThemeSync(reader);
        Colors = _theme.GetGuiColors()
            .Where(pair => pair.Value is string)
            .ToDictionary(pair => pair.Key, pair => (string)pair.Value, StringComparer.Ordinal);
    }

    /// <summary>Cores de interface do tema (<c>editor.background</c>, <c>editorLineNumber.foreground</c>…).</summary>
    public IReadOnlyDictionary<string, string> Colors { get; }

    public IBrush? Brush(string key) => Colors.TryGetValue(key, out var value) && Color.TryParse(value, out var color) ? new SolidColorBrush(color) : null;

    public string? ScopeForExtension(string extension) =>
        _grammars.GetLanguageByExtension(extension) is { } language ? _grammars.GetScopeByLanguageId(language.Id) : null;

    public IRawTheme GetTheme(string scopeName) => _theme;

    public IRawGrammar GetGrammar(string scopeName) => _grammars.GetGrammar(scopeName);

    public ICollection<string> GetInjections(string scopeName) => _grammars.GetInjections(scopeName);

    public IRawTheme GetDefaultTheme() => _theme;
}