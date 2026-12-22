using System.Globalization;
using System.Text;

namespace Csharp.Editor.Core.Data;

/// <summary>Uma string do C# com o valor já decodificado; os buracos da interpolação viram parâmetros <c>@p1</c>, <c>@p2</c>…</summary>
/// <param name="Start">Onde o literal começa no documento, contando o prefixo (<c>$</c>, <c>@</c>).</param>
/// <param name="End">Logo depois das aspas que fecham.</param>
public sealed record CodeString(string Text, int Start, int End);

/// <summary>
/// SQL escrito em strings do C# (Dapper, ADO.NET): acha o literal sob o cursor sem o Roslyn, que roda em outro
/// processo, e adapta os parâmetros ao banco. Lê literais comuns, verbatim, raw e interpolados; não junta
/// concatenações.
/// </summary>
public static class CodeSql
{
    private static readonly string[] StatementWords = ["SELECT", "WITH", "INSERT", "UPDATE", "DELETE", "MERGE"];

    /// <summary>O literal que contém <paramref name="offset"/>, ou nulo fora de string.</summary>
    public static CodeString? At(string text, int offset)
    {
        var position = 0;
        while (position < text.Length)
        {
            var current = text[position];
            if (current == '/' && Next(text, position) == '/')
            {
                position = LineEnd(text, position);
            }
            else if (current == '/' && Next(text, position) == '*')
            {
                var close = text.IndexOf("*/", position + 2, StringComparison.Ordinal);
                position = close < 0 ? text.Length : close + 2;
            }
            else if (current == '\'')
            {
                position = CharLiteralEnd(text, position);
            }
            else if (StringStart(text, position) is { } start)
            {
                var literal = Read(text, position, start);
                if (offset >= literal.Start && offset <= literal.End)
                    return literal;
                if (literal.Start > offset)
                    return null;

                position = literal.End;
            }
            else
            {
                position++;
            }
        }

        return null;
    }

    /// <summary>Começa como uma instrução SQL (<c>SELECT</c>, <c>WITH</c>, <c>UPDATE</c>…), depois de comentários.</summary>
    public static bool IsSql(string text) =>
        SqlContext.Tokenize(text).FirstOrDefault(token => token.Kind != SqlTokenKind.Comment) is { Kind: SqlTokenKind.Word } first
        && StatementWords.Contains(first.Text, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Parâmetros na sintaxe do banco: no PostgreSQL, <c>@nome</c> e <c>:nome</c> viram <c>$1</c>, <c>$2</c>… (o mesmo
    /// nome, o mesmo número); no Oracle, <c>@nome</c> vira <c>:nome</c>. Strings, comentários, <c>::</c> e
    /// <c>tabela@dblink</c> ficam como estão.
    /// </summary>
    public static string ForDatabase(string sql, DatabaseKind kind)
    {
        var tokens = SqlContext.Tokenize(sql);
        var output = new StringBuilder(sql.Length);
        var numbers = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var copied = 0;
        for (var index = 0; index + 1 < tokens.Count; index++)
        {
            if (Parameter(tokens, index) is not { } name)
                continue;

            var replacement = kind == DatabaseKind.PostgreSql
                ? "$" + (numbers.TryGetValue(name, out var number) ? number : numbers[name] = numbers.Count + 1).ToString(CultureInfo.InvariantCulture)
                : ":" + name;
            output.Append(sql, copied, tokens[index].Start - copied).Append(replacement);
            copied = tokens[index + 1].End;
            index++;
        }

        return output.Append(sql, copied, sql.Length - copied).ToString();
    }

    private static string? Parameter(IReadOnlyList<SqlToken> tokens, int index)
    {
        var marker = tokens[index];
        var name = tokens[index + 1];
        if (marker.Kind != SqlTokenKind.Symbol || marker.Text is not ("@" or ":") || name.Kind != SqlTokenKind.Word || name.Start != marker.End)
            return null;

        var previous = index > 0 ? tokens[index - 1] : null;
        var touchesPrevious = previous is not null && previous.End == marker.Start;
        if (marker.Text == ":" && touchesPrevious && previous!.Text == ":")
            return null;
        if (marker.Text == "@" && touchesPrevious && previous!.Kind is SqlTokenKind.Word or SqlTokenKind.Quoted)
            return null;

        return char.IsLetterOrDigit(name.Text[0]) || name.Text[0] == '_' ? name.Text : null;
    }

    private readonly record struct Opening(int Dollars, bool Verbatim, int Quotes, int ContentStart);

    private static Opening? StringStart(string text, int position)
    {
        if (position > 0 && (char.IsLetterOrDigit(text[position - 1]) || text[position - 1] == '_'))
            return null;

        var at = position;
        var dollars = 0;
        var verbatim = false;
        while (at < text.Length && (text[at] == '$' || (text[at] == '@' && !verbatim)))
        {
            if (text[at] == '$')
                dollars++;
            else
                verbatim = true;

            at++;
        }

        if (at >= text.Length || text[at] != '"')
            return null;

        var quotes = 0;
        while (at + quotes < text.Length && text[at + quotes] == '"')
            quotes++;

        if (quotes == 2)
            quotes = 1;

        return new Opening(dollars, verbatim, quotes >= 3 ? quotes : 1, at + (quotes >= 3 ? quotes : 1));
    }

    private static CodeString Read(string text, int start, Opening opening) => opening.Quotes >= 3
        ? ReadRaw(text, start, opening)
        : ReadQuoted(text, start, opening);

    private static CodeString ReadQuoted(string text, int start, Opening opening)
    {
        var value = new StringBuilder();
        var holes = 0;
        var position = opening.ContentStart;
        while (position < text.Length)
        {
            var current = text[position];
            if (current == '"')
            {
                if (opening.Verbatim && Next(text, position) == '"')
                {
                    value.Append('"');
                    position += 2;
                    continue;
                }

                return new CodeString(value.ToString(), start, position + 1);
            }

            if (!opening.Verbatim && current is '\n' or '\r')
                break;

            if (!opening.Verbatim && current == '\\' && position + 1 < text.Length)
            {
                position = Escape(text, position, value);
                continue;
            }

            if (opening.Dollars > 0 && current is '{' or '}')
            {
                if (Next(text, position) == current)
                {
                    value.Append(current);
                    position += 2;
                    continue;
                }

                if (current == '{')
                {
                    value.Append("@p").Append(++holes);
                    position = HoleEnd(text, position + 1, 1);
                    continue;
                }
            }

            value.Append(current);
            position++;
        }

        return new CodeString(value.ToString(), start, position);
    }

    private static CodeString ReadRaw(string text, int start, Opening opening)
    {
        var closing = new string('"', opening.Quotes);
        var braces = new string('{', Math.Max(opening.Dollars, 1));
        var content = new StringBuilder();
        var holes = 0;
        var position = opening.ContentStart;
        var end = text.Length;
        while (position < text.Length)
        {
            if (string.CompareOrdinal(text, position, closing, 0, closing.Length) == 0)
            {
                end = position + closing.Length;
                while (end < text.Length && text[end] == '"')
                    end++;

                break;
            }

            if (opening.Dollars > 0 && string.CompareOrdinal(text, position, braces, 0, braces.Length) == 0 && Next(text, position + braces.Length - 1) != '{')
            {
                content.Append("@p").Append(++holes);
                position = HoleEnd(text, position + braces.Length, 1);
                while (position < text.Length && text[position] == '}')
                    position++;

                continue;
            }

            content.Append(text[position]);
            position++;
        }

        return new CodeString(Dedent(content.ToString()), start, end);
    }

    /// <summary>Raw string de várias linhas: tira a primeira quebra, a última linha e o recuo dela.</summary>
    private static string Dedent(string content)
    {
        var lines = content.ReplaceLineEndings("\n").Split('\n');
        if (lines.Length < 2 || !string.IsNullOrWhiteSpace(lines[0]) || !string.IsNullOrWhiteSpace(lines[^1]))
            return content;

        var indent = lines[^1].Length;
        return string.Join('\n', lines[1..^1].Select(line => line.Length >= indent && string.IsNullOrWhiteSpace(line[..indent]) ? line[indent..] : line.TrimStart()));
    }

    /// <summary>Fim do buraco <c>{…}</c>, contando chaves e pulando strings dentro dele.</summary>
    private static int HoleEnd(string text, int position, int depth)
    {
        while (position < text.Length && depth > 0)
        {
            var current = text[position];
            if (current == '{')
            {
                depth++;
            }
            else if (current == '}')
            {
                depth--;
            }
            else if (current == '\'')
            {
                position = CharLiteralEnd(text, position);
                continue;
            }
            else if (StringStart(text, position) is { } nested)
            {
                position = Read(text, position, nested).End;
                continue;
            }

            position++;
        }

        return position;
    }

    private static int Escape(string text, int position, StringBuilder value)
    {
        var code = text[position + 1];
        switch (code)
        {
            case 'n': value.Append('\n'); break;
            case 't': value.Append('\t'); break;
            case 'r': value.Append('\r'); break;
            case '0': value.Append('\0'); break;
            case 'u' when position + 6 <= text.Length && int.TryParse(text.AsSpan(position + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var unicode):
                value.Append((char)unicode);
                return position + 6;
            default: value.Append(code); break;
        }

        return position + 2;
    }

    private static int CharLiteralEnd(string text, int position)
    {
        var at = position + 1;
        while (at < text.Length && text[at] != '\'' && text[at] != '\n')
            at += text[at] == '\\' ? 2 : 1;

        return Math.Min(at + 1, text.Length);
    }

    private static int LineEnd(string text, int position)
    {
        var end = text.IndexOf('\n', position);
        return end < 0 ? text.Length : end;
    }

    private static char Next(string text, int position) => position + 1 < text.Length ? text[position + 1] : '\0';
}