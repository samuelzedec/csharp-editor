using Csharp.Editor.App.Features.Editor;

using TextMateSharp.Grammars;
using TextMateSharp.Registry;

namespace Csharp.Editor.App.Infrastructure.Markdown;

/// <summary>Realce TextMate de um trecho de código, com o tema do editor. Roda fora da UI thread.</summary>
internal static class CodeHighlighter
{
    private const int MaxLength = 60_000;

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = ".cs",
        ["c#"] = ".cs",
        ["bash"] = ".sh",
        ["shell"] = ".sh",
        ["zsh"] = ".sh",
        ["console"] = ".sh",
        ["javascript"] = ".js",
        ["typescript"] = ".ts",
        ["python"] = ".py",
        ["markdown"] = ".md",
        ["yaml"] = ".yml",
        ["razor"] = ".cshtml",
        ["axaml"] = ".xml",
        ["xaml"] = ".xml",
        ["csproj"] = ".xml",
        ["powershell"] = ".ps1",
        ["rust"] = ".rs",
    };

    private static readonly Lock Gate = new();
    private static EditorTheme? _theme;
    private static Registry? _registry;

    public static IReadOnlyList<CodeSpan> Highlight(string code, string? language)
    {
        if (string.IsNullOrWhiteSpace(language) || code.Length > MaxLength)
            return [new CodeSpan(code, null)];

        lock (Gate)
        {
            _theme ??= new EditorTheme();
            _registry ??= new Registry(_theme);
            if (_theme.ScopeForExtension(Extensions.GetValueOrDefault(language) ?? $".{language}") is not { } scope || _registry.LoadGrammar(scope) is not { } grammar)
                return [new CodeSpan(code, null)];

            return Tokenize(code, grammar, _registry);
        }
    }

    private static List<CodeSpan> Tokenize(string code, IGrammar grammar, Registry registry)
    {
        var theme = registry.GetTheme();
        var spans = new List<CodeSpan>();
        IStateStack? state = null;
        var lines = code.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var result = grammar.TokenizeLine(line, state, TimeSpan.FromMilliseconds(200));
            state = result.RuleStack;
            foreach (var token in result.Tokens)
            {
                var start = Math.Min(token.StartIndex, line.Length);
                var end = Math.Min(token.EndIndex, line.Length);
                if (end <= start)
                    continue;

                var foreground = theme.Match(token.Scopes).Select(rule => rule.foreground).FirstOrDefault(id => id > 0);
                Append(spans, line[start..end], foreground > 0 ? theme.GetColor(foreground) : null);
            }

            if (i < lines.Length - 1)
                Append(spans, "\n", spans is [.., var last] ? last.Color : null);
        }

        return spans;
    }

    private static void Append(List<CodeSpan> spans, string text, string? color)
    {
        if (spans is [.., var last] && last.Color == color)
            spans[^1] = last with { Text = last.Text + text };
        else
            spans.Add(new CodeSpan(text, color));
    }
}