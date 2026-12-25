using Avalonia.Media;

using TextMateSharp.Grammars;
using TextMateSharp.Internal.Grammars.Reader;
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

    /// <summary>
    /// Gramáticas que o TextMateSharp não traz, embutidas em <c>Theme/Grammars/</c> (atribuição em
    /// <c>THIRD-PARTY-NOTICES.md</c>): extensão → (escopo, recurso).
    /// </summary>
    private static readonly Dictionary<string, (string Scope, string Resource)> ExtraGrammars = new(StringComparer.OrdinalIgnoreCase)
    {
        [".tf"] = ("source.hcl.terraform", "terraform"),
        [".tfvars"] = ("source.hcl.terraform", "terraform"),
        [".hcl"] = ("source.hcl", "hcl"),
    };

    /// <summary>Extensões XML do .NET que o TextMateSharp não mapeia: extensão → id de linguagem.</summary>
    private static readonly Dictionary<string, string> ExtensionAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        [".slnx"] = "xml",
        [".resx"] = "xml",
        [".config"] = "xml",
        [".runsettings"] = "xml",
    };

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
        ExtraGrammars.TryGetValue(extension, out var extra) ? extra.Scope
        : ExtensionAliases.TryGetValue(extension, out var alias) ? _grammars.GetScopeByLanguageId(alias)
        : _grammars.GetLanguageByExtension(extension) is { } language ? _grammars.GetScopeByLanguageId(language.Id) : null;

    /// <summary>Gramática pelo id de linguagem (<c>csharp</c>, <c>json</c>…) ou, se não houver, pela extensão.</summary>
    public string? ScopeForLanguage(string languageId) =>
        _grammars.GetScopeByLanguageId(languageId) is { Length: > 0 } scope ? scope : ScopeForExtension("." + languageId);

    /// <summary>
    /// Gramática pelo nome do arquivo: extensão primeiro; depois nomes conhecidos sem extensão
    /// (<c>Dockerfile</c>, <c>Makefile</c>), que o TextMateSharp não mapeia sozinho.
    /// </summary>
    public string? ScopeForFile(string fileName) =>
        ScopeForExtension(Path.GetExtension(fileName)) is { } scope
            ? scope
            : LanguageIdForFileName(fileName) is { } languageId ? _grammars.GetScopeByLanguageId(languageId) : null;

    internal static string? LanguageIdForFileName(string fileName) => fileName.ToLowerInvariant() switch
    {
        "dockerfile" or "containerfile" => "dockerfile",
        var name when name.StartsWith("dockerfile.", StringComparison.Ordinal) || name.EndsWith(".dockerfile", StringComparison.Ordinal) => "dockerfile",
        "makefile" or "gnumakefile" => "makefile",
        _ => null,
    };

    public IRawTheme GetTheme(string scopeName) => _theme;

    public IRawGrammar GetGrammar(string scopeName)
    {
        foreach (var (scope, resource) in ExtraGrammars.Values)
        {
            if (scope != scopeName)
                continue;

            var name = $"Csharp.Editor.App.Grammars.{resource}.tmGrammar.json";
            using var stream = typeof(EditorTheme).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"Recurso {name} não encontrado.");
            using var reader = new StreamReader(stream);
            return GrammarReader.ReadGrammarSync(reader);
        }

        return _grammars.GetGrammar(scopeName);
    }

    public ICollection<string> GetInjections(string scopeName) => _grammars.GetInjections(scopeName);

    public IRawTheme GetDefaultTheme() => _theme;
}