using Csharp.Editor.App.Features.Editor;

using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace Csharp.Editor.App.Features.Markdown;

/// <summary>Trecho de uma linha de código com a cor do tema (<c>null</c> = cor padrão do texto).</summary>
internal sealed record CodeToken(string Text, string? Color, bool Bold = false, bool Italic = false);

/// <summary>
/// Realce TextMate dos blocos de código do Markdown, com as gramáticas e o tema do editor (ADR-0013).
/// Roda fora da UI thread; o <see cref="Registry"/> não é thread-safe, então as chamadas são serializadas.
/// </summary>
internal sealed class CodeHighlighter
{
    private static readonly TimeSpan LineTimeout = TimeSpan.FromSeconds(1);

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cs"] = "csharp",
        ["c#"] = "csharp",
        ["sh"] = "shellscript",
        ["bash"] = "shellscript",
        ["zsh"] = "shellscript",
        ["shell"] = "shellscript",
        ["console"] = "shellscript",
        ["yml"] = "yaml",
        ["js"] = "javascript",
        ["ts"] = "typescript",
        ["md"] = "markdown",
        ["ps1"] = "powershell",
        ["pwsh"] = "powershell",
        ["docker"] = "dockerfile",
        ["xaml"] = "xml",
        ["axaml"] = "xml",
        ["csproj"] = "xml",
        ["jsonc"] = "json",
    };

    private readonly Lock _gate = new();
    private readonly EditorTheme _theme;
    private readonly Registry _registry;
    private readonly Dictionary<string, IGrammar?> _grammars = new(StringComparer.OrdinalIgnoreCase);

    public CodeHighlighter(EditorTheme theme)
    {
        _theme = theme;
        _registry = new Registry(theme);
    }

    public static CodeHighlighter Shared => field ??= new CodeHighlighter(new EditorTheme());

    /// <summary>Linhas com trechos coloridos; sem gramática para a linguagem, uma linha por trecho sem cor.</summary>
    public IReadOnlyList<IReadOnlyList<CodeToken>> Highlight(string? language, string code)
    {
        var lines = code.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        lock (_gate)
        {
            if (GrammarFor(language) is not { } grammar)
                return [.. lines.Select(line => (IReadOnlyList<CodeToken>)[new CodeToken(line, null)])];

            var theme = _registry.GetTheme();
            IStateStack? state = null;
            List<IReadOnlyList<CodeToken>> result = new(lines.Length);
            foreach (var line in lines)
            {
                var tokenized = grammar.TokenizeLine(line, state, LineTimeout);
                state = tokenized.RuleStack;
                List<CodeToken> tokens = [];
                foreach (var token in tokenized.Tokens)
                {
                    var start = Math.Min(token.StartIndex, line.Length);
                    var end = Math.Min(token.EndIndex, line.Length);
                    if (end <= start)
                        continue;

                    string? color = null;
                    var bold = false;
                    var italic = false;
                    foreach (var rule in theme.Match(token.Scopes))
                    {
                        if (rule.foreground > 0 && color is null)
                            color = theme.GetColor(rule.foreground);

                        if (rule.fontStyle > 0)
                        {
                            bold |= (rule.fontStyle & TextMateSharp.Themes.FontStyle.Bold) != 0;
                            italic |= (rule.fontStyle & TextMateSharp.Themes.FontStyle.Italic) != 0;
                        }
                    }

                    tokens.Add(new CodeToken(line[start..end], color, bold, italic));
                }

                result.Add(tokens);
            }

            return result;
        }
    }

    private IGrammar? GrammarFor(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
            return null;

        var id = language.Split([' ', '{', ','], 2, StringSplitOptions.RemoveEmptyEntries)[0];
        if (_grammars.TryGetValue(id, out var cached))
            return cached;

        var scope = _theme.ScopeForLanguage(Aliases.GetValueOrDefault(id, id));
        IGrammar? grammar = null;
        if (scope is not null)
        {
            try
            {
                grammar = _registry.LoadGrammar(scope);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException)
            {
                grammar = null;
            }
        }

        _grammars[id] = grammar;
        return grammar;
    }
}