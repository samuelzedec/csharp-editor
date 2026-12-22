namespace Csharp.Editor.Core.Data;

public enum SqlTokenKind
{
    Word,
    Quoted,
    String,
    Comment,
    Symbol,
}

public sealed record SqlToken(SqlTokenKind Kind, string Text, int Start, int End);

/// <summary>Tabela citada numa instrução, com o nome como o banco guarda.</summary>
public sealed record TableReference(string? Owner, string Name, string? Alias);

/// <summary>O que está sendo digitado no cursor.</summary>
/// <param name="From">Onde começa o nome digitado (o trecho que o completar substitui).</param>
/// <param name="Typed">O nome parcial; depois de <c>a.</c> sem nada digitado, o último nome do caminho como escrito,
/// para a inserção seguir a caixa da instrução.</param>
/// <param name="Path">Depois de <c>a.</c> ou <c>a.b.</c>: os nomes do caminho. Vazio num nome solto.</param>
/// <param name="TablesOnly">Só cabe nome de tabela (depois de <c>FROM</c>, <c>JOIN</c>...).</param>
public sealed record SqlCompletionScope(int From, string Typed, IReadOnlyList<string> Path, bool TablesOnly)
{
    public bool IsMember => Path.Count > 0;
}

/// <summary>
/// Leitura de SQL só o bastante para completar nomes: quais tabelas a instrução usa (com os apelidos) e que tipo de
/// nome está no cursor. Portado do OraView; os nomes sem aspas seguem a regra de cada banco (maiúsculas no Oracle,
/// minúsculas no PostgreSQL).
/// </summary>
public static class SqlContext
{
    private const int MaxJoinedTokens = 5;

    private static readonly HashSet<string> NotAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "WHERE", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL", "ON", "USING", "GROUP", "ORDER",
        "HAVING", "CONNECT", "START", "UNION", "MINUS", "INTERSECT", "EXCEPT", "SET", "VALUES", "FETCH", "OFFSET", "FOR",
        "WITH", "PARTITION", "SAMPLE", "PIVOT", "UNPIVOT", "SELECT", "RETURNING", "RETURN", "LOG", "WHEN", "THEN", "AND",
        "OR", "MODEL", "WINDOW", "LIMIT",
    };

    private static readonly string[] TableKeywords = ["FROM", "JOIN", "UPDATE", "INTO", "USING", "TABLE"];

    private static readonly string[] ClauseKeywords = ["SELECT", "FROM", "WHERE", "SET", "BY", "VALUES", "INTO", "ON"];

    public static IReadOnlyList<SqlToken> Tokenize(string text)
    {
        var tokens = new List<SqlToken>();
        var position = 0;
        while (position < text.Length)
        {
            if (char.IsWhiteSpace(text[position]))
            {
                position++;
                continue;
            }

            var (kind, end) = Scan(text, position);
            tokens.Add(new SqlToken(kind, text[position..end], position, end));
            position = end;
        }

        return tokens;
    }

    /// <summary>O nome como o dicionário guarda: sem aspas, na caixa do banco; entre aspas, como escrito.</summary>
    public static string StoredName(SqlToken token, DatabaseKind kind) =>
        token.Kind == SqlTokenKind.Quoted
            ? token.Text.Trim('"')
            : kind == DatabaseKind.Oracle ? token.Text.ToUpperInvariant() : token.Text.ToLowerInvariant();

    /// <summary>Os tokens da instrução em volta do cursor, sem comentários.</summary>
    public static IReadOnlyList<SqlToken> StatementTokens(IReadOnlyList<SqlToken> tokens, int cursor)
    {
        var code = tokens.Where(token => token.Kind != SqlTokenKind.Comment).ToList();
        var ends = code.Where(token => IsSymbol(token, ";")).Select(token => token.Start).ToList();
        var start = ends.Where(at => at < cursor).DefaultIfEmpty(-1).Max();
        var end = ends.Where(at => at >= cursor).DefaultIfEmpty(int.MaxValue).Min();
        return code.Where(token => token.Start > start && token.Start < end).ToList();
    }

    /// <summary>Tabelas citadas depois de <c>FROM</c> (com vírgulas), <c>JOIN</c>, <c>UPDATE</c>, <c>INTO</c> e <c>USING</c>.</summary>
    public static IReadOnlyList<TableReference> TableReferences(IReadOnlyList<SqlToken> tokens, DatabaseKind kind)
    {
        var references = new List<TableReference>();
        for (var index = 0; index < tokens.Count; index++)
        {
            if (!IsWord(tokens[index], TableKeywords))
                continue;

            var list = IsWord(tokens[index], "FROM");
            var at = index + 1;
            while (ReadReference(tokens, at, kind) is { } read)
            {
                references.Add(read.Reference);
                at = read.Next;
                if (!list || at >= tokens.Count || !IsSymbol(tokens[at], ","))
                    break;

                at++;
            }
        }

        return references;
    }

    /// <summary>A tabela juntada logo antes de um <c>ON</c> que termina em <paramref name="from"/>
    /// (<c>JOIN t c ON |</c>), para sugerir a condição; nulo em qualquer outro lugar.</summary>
    public static TableReference? JoinedBefore(IReadOnlyList<SqlToken> tokens, int from, DatabaseKind kind)
    {
        var before = tokens.Where(token => token.End <= from && token.Kind != SqlTokenKind.Comment).ToList();
        var on = before.Count - 1;
        if (on < 0 || !IsWord(before[on], "ON"))
            return null;

        for (var at = on - 1; at >= Math.Max(0, on - 1 - MaxJoinedTokens); at--)
        {
            if (!IsWord(before[at], "JOIN"))
                continue;

            return ReadReference(before, at + 1, kind) is { } read && read.Next == on ? read.Reference : null;
        }

        return null;
    }

    /// <summary>O que está sendo digitado no cursor; nulo dentro de string ou comentário.</summary>
    public static SqlCompletionScope? Scope(IReadOnlyList<SqlToken> tokens, int cursor, DatabaseKind kind)
    {
        if (tokens.Any(token => token.Start < cursor && cursor <= token.End && token.Kind is SqlTokenKind.String or SqlTokenKind.Comment))
            return null;

        var partial = tokens.FirstOrDefault(token => IsName(token) && token.Start < cursor && token.End == cursor);
        var from = partial?.Start ?? cursor;
        var typed = partial?.Text ?? string.Empty;
        var before = tokens.Where(token => token.End <= from && token.Kind != SqlTokenKind.Comment).ToList();
        var (path, index) = PathBefore(before, before.Count - 1, kind);
        if (path.Count > 0)
            return new SqlCompletionScope(from, typed.Length == 0 ? before[^2].Text : typed, path, TablesOnly: false);

        return new SqlCompletionScope(from, typed, [], ExpectsTable(before, index));
    }

    /// <summary>
    /// Texto a inserir para um nome guardado: entre aspas quando o nome precisa, senão na caixa que o usuário está
    /// digitando (o banco ignora a caixa de nomes sem aspas).
    /// </summary>
    public static string Insertion(string name, string typed, DatabaseKind kind)
    {
        if (!IsPlainName(name, kind))
            return $"\"{name.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

        var letters = typed.Where(char.IsLetter).ToList();
        if (letters.Count == 0)
            return name;

        if (letters.All(char.IsLower))
            return name.ToLowerInvariant();

        return letters.All(char.IsUpper) ? name.ToUpperInvariant() : name;
    }

    /// <summary>Uma palavra-chave na caixa que o usuário está digitando (maiúsculas quando não dá para saber).</summary>
    public static string Keyword(string keyword, string typed) =>
        typed.Any(char.IsLetter) && typed.Where(char.IsLetter).All(char.IsLower) ? keyword.ToLowerInvariant() : keyword.ToUpperInvariant();

    private static bool IsPlainName(string name, DatabaseKind kind)
    {
        if (name.Length == 0 || !(char.IsAsciiLetter(name[0]) || (kind == DatabaseKind.PostgreSql && name[0] == '_')))
            return false;

        return kind == DatabaseKind.Oracle
            ? name.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c is '_' or '$' or '#')
            : name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '_' or '$');
    }

    private static (SqlTokenKind Kind, int End) Scan(string text, int start)
    {
        var rest = text.AsSpan(start);
        if (rest.StartsWith("--"))
        {
            var newline = text.IndexOf('\n', start);
            return (SqlTokenKind.Comment, newline < 0 ? text.Length : newline);
        }

        if (rest.StartsWith("/*"))
            return (SqlTokenKind.Comment, Until(text, "*/", start + 2));

        var prefix = rest.Length > 0 && rest[0] is 'n' or 'N' ? 1 : 0;
        if (rest.Length > prefix + 2 && rest[prefix] is 'q' or 'Q' && rest[prefix + 1] == '\'')
        {
            var open = rest[prefix + 2];
            var close = open switch { '[' => ']', '{' => '}', '(' => ')', '<' => '>', _ => open };
            return (SqlTokenKind.String, Until(text, $"{close}'", start + prefix + 3));
        }

        if (rest.Length > prefix && rest[prefix] == '\'')
        {
            var at = start + prefix + 1;
            while (at < text.Length)
            {
                if (text[at] == '\'')
                {
                    if (at + 1 < text.Length && text[at + 1] == '\'')
                    {
                        at += 2;
                        continue;
                    }

                    return (SqlTokenKind.String, at + 1);
                }

                at++;
            }

            return (SqlTokenKind.String, text.Length);
        }

        if (rest[0] == '"')
            return (SqlTokenKind.Quoted, Until(text, "\"", start + 1));

        var end = start;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '$' or '#'))
            end++;

        return end > start ? (SqlTokenKind.Word, end) : (SqlTokenKind.Symbol, start + 1);
    }

    private static int Until(string text, string marker, int from)
    {
        var at = text.IndexOf(marker, from, StringComparison.Ordinal);
        return at < 0 ? text.Length : at + marker.Length;
    }

    private static bool IsName(SqlToken? token) => token?.Kind is SqlTokenKind.Word or SqlTokenKind.Quoted;

    private static bool IsWord(SqlToken? token, params string[] words) =>
        token?.Kind == SqlTokenKind.Word && words.Contains(token.Text, StringComparer.OrdinalIgnoreCase);

    private static bool IsSymbol(SqlToken? token, string symbol) => token?.Kind == SqlTokenKind.Symbol && token.Text == symbol;

    private static SqlToken? At(IReadOnlyList<SqlToken> tokens, int index) => index >= 0 && index < tokens.Count ? tokens[index] : null;

    /// <summary>Lê <c>[dono.]nome [AS] [apelido]</c> a partir de <paramref name="index"/>.</summary>
    private static (TableReference Reference, int Next)? ReadReference(IReadOnlyList<SqlToken> tokens, int index, DatabaseKind kind)
    {
        if (At(tokens, index) is not { } first || !IsName(first))
            return null;

        var next = index + 1;
        string? owner = null;
        var name = StoredName(first, kind);
        if (IsSymbol(At(tokens, next), "."))
        {
            if (At(tokens, next + 1) is not { } second || !IsName(second))
                return null;

            owner = name;
            name = StoredName(second, kind);
            next += 2;
        }

        if (IsWord(At(tokens, next), "AS"))
            next++;

        var candidate = At(tokens, next);
        var alias = IsName(candidate) && !NotAliases.Contains(candidate!.Text) ? candidate : null;
        return (new TableReference(owner, name, alias is null ? null : StoredName(alias, kind)), next + (alias is null ? 0 : 1));
    }

    /// <summary>Nomes antes de um ponto final, lidos de trás para frente: <c>a.b.</c> dá <c>[A, B]</c>.</summary>
    private static (List<string> Path, int Index) PathBefore(IReadOnlyList<SqlToken> tokens, int index, DatabaseKind kind)
    {
        var path = new List<string>();
        var at = index;
        while (IsSymbol(At(tokens, at), ".") && At(tokens, at - 1) is { } name && IsName(name))
        {
            path.Insert(0, StoredName(name, kind));
            at -= 2;
        }

        return (path, at);
    }

    private static bool ExpectsTable(IReadOnlyList<SqlToken> tokens, int index)
    {
        var previous = At(tokens, index);
        if (IsWord(previous, TableKeywords))
            return true;

        return IsSymbol(previous, ",") && ClauseBefore(tokens, index - 1) == "FROM";
    }

    private static string? ClauseBefore(IReadOnlyList<SqlToken> tokens, int index)
    {
        var depth = 0;
        for (var at = index; at >= 0; at--)
        {
            var token = tokens[at];
            if (IsSymbol(token, ")"))
                depth++;
            else if (IsSymbol(token, "("))
                depth--;
            else if (depth == 0 && token.Kind == SqlTokenKind.Word && ClauseKeywords.Contains(token.Text, StringComparer.OrdinalIgnoreCase))
                return token.Text.ToUpperInvariant();

            if (depth < 0)
                return null;
        }

        return null;
    }
}