namespace Csharp.Editor.Core.Data;

/// <summary>O que uma instrução faz com o banco, para a política de acesso e para as ferramentas do Claude.</summary>
public enum StatementKind
{
    /// <summary>Só lê: <c>SELECT</c>, <c>WITH</c> sem escrita, <c>EXPLAIN</c> sem <c>ANALYZE</c>, <c>SHOW</c>.</summary>
    Read,

    /// <summary>Muda dados ou estrutura, ou não dá para garantir que não muda (bloco PL/SQL, chamada de procedure).</summary>
    Write,

    /// <summary><c>COMMIT</c>, <c>ROLLBACK</c>, <c>SAVEPOINT</c>.</summary>
    Transaction,
}

/// <summary>Uma instrução do texto, com a posição no texto original.</summary>
public sealed record SqlStatement(string Text, int Start, int Length);

/// <summary>
/// Lê SQL sem executar: separa instruções e diz se cada uma escreve. Entende strings, identificadores entre aspas,
/// comentários, <c>$tag$</c> do PostgreSQL, <c>q'[...]'</c> do Oracle e blocos PL/SQL terminados por <c>/</c>.
/// Na dúvida, classifica como escrita.
/// </summary>
public static class SqlScript
{
    private static readonly HashSet<string> ReadStarts = new(StringComparer.OrdinalIgnoreCase) { "SELECT", "SHOW", "VALUES", "TABLE", "DESC", "DESCRIBE" };
    private static readonly HashSet<string> WriteWords = new(StringComparer.OrdinalIgnoreCase) { "INSERT", "UPDATE", "DELETE", "MERGE", "UPSERT", "TRUNCATE", "CREATE", "ALTER", "DROP", "GRANT", "REVOKE" };
    private static readonly HashSet<string> TransactionStarts = new(StringComparer.OrdinalIgnoreCase) { "COMMIT", "ROLLBACK", "SAVEPOINT", "END", "ABORT" };
    private static readonly HashSet<string> PlSqlStarts = new(StringComparer.OrdinalIgnoreCase) { "BEGIN", "DECLARE" };
    private static readonly HashSet<string> PlSqlUnits = new(StringComparer.OrdinalIgnoreCase) { "PROCEDURE", "FUNCTION", "PACKAGE", "TRIGGER", "TYPE", "LIBRARY" };

    /// <summary>Separa o texto em instruções. No Oracle, blocos PL/SQL vão até uma linha com só <c>/</c>.</summary>
    public static IReadOnlyList<SqlStatement> Split(string text, DatabaseKind kind)
    {
        List<SqlStatement> statements = [];
        var start = 0;
        var index = 0;
        while (index < text.Length)
        {
            var statementStart = SkipBlank(text, start);
            if (kind == DatabaseKind.Oracle && IsPlSqlBlock(text, statementStart))
            {
                var end = FindSlashLine(text, statementStart);
                Add(statements, text, statementStart, end.BlockEnd, keepSemicolon: true);
                start = index = end.Next;
                continue;
            }

            index = Skip(text, index, kind);
            if (index < text.Length && text[index] == ';')
            {
                Add(statements, text, statementStart, index, keepSemicolon: false);
                start = ++index;
            }
            else if (index < text.Length)
            {
                index++;
            }
        }

        Add(statements, text, SkipBlank(text, start), text.Length, keepSemicolon: false);
        return statements;
    }

    /// <summary>A instrução do texto que contém a posição do cursor (ou a última antes dela).</summary>
    public static SqlStatement? At(string text, int caret, DatabaseKind kind)
    {
        var statements = Split(text, kind);
        return statements.FirstOrDefault(statement => caret >= statement.Start && caret <= statement.Start + statement.Length + 1)
            ?? statements.LastOrDefault(statement => statement.Start <= caret);
    }

    public static StatementKind Classify(string statement, DatabaseKind kind)
    {
        var words = Words(statement, kind).ToList();
        if (words.Count == 0)
            return StatementKind.Read;

        var first = words[0];
        if (TransactionStarts.Contains(first))
            return StatementKind.Transaction;

        if (first.Equals("EXPLAIN", StringComparison.OrdinalIgnoreCase))
        {
            var analyzes = words.Skip(1).TakeWhile(word => !IsStatementStart(word)).Any(word => word.Equals("ANALYZE", StringComparison.OrdinalIgnoreCase));
            return analyzes && words.Any(WriteWords.Contains) ? StatementKind.Write : StatementKind.Read;
        }

        if (first.Equals("WITH", StringComparison.OrdinalIgnoreCase) || ReadStarts.Contains(first))
        {
            var locks = words.Zip(words.Skip(1)).Any(pair => pair.First.Equals("FOR", StringComparison.OrdinalIgnoreCase) && pair.Second.Equals("UPDATE", StringComparison.OrdinalIgnoreCase));
            var into = first.Equals("SELECT", StringComparison.OrdinalIgnoreCase) && kind == DatabaseKind.PostgreSql && words.Any(word => word.Equals("INTO", StringComparison.OrdinalIgnoreCase));
            return locks || into || words.Skip(1).Any(WriteWords.Contains) ? StatementKind.Write : StatementKind.Read;
        }

        return StatementKind.Write;
    }

    /// <summary>Verdadeiro quando o texto tem uma instrução só (um <c>;</c> no fim é aceito).</summary>
    public static bool IsSingleStatement(string text, DatabaseKind kind) => Split(text, kind).Count == 1;

    private static bool IsStatementStart(string word) => ReadStarts.Contains(word) || WriteWords.Contains(word) || word.Equals("WITH", StringComparison.OrdinalIgnoreCase);

    /// <summary>O texto com strings, comentários e identificadores entre aspas trocados por espaços, nas mesmas posições.</summary>
    public static string StripLiterals(string text, DatabaseKind kind)
    {
        var chars = text.ToCharArray();
        var index = 0;
        while (index < text.Length)
        {
            var skipped = SkipLiteral(text, index, kind);
            if (skipped == index)
            {
                index++;
                continue;
            }

            for (var position = index; position < skipped; position++)
            {
                if (chars[position] != '\n')
                    chars[position] = ' ';
            }

            index = skipped;
        }

        return new string(chars);
    }

    /// <summary>Palavras fora de strings, comentários e identificadores entre aspas.</summary>
    public static IEnumerable<string> Words(string text, DatabaseKind kind)
    {
        var index = 0;
        while (index < text.Length)
        {
            var skipped = SkipLiteral(text, index, kind);
            if (skipped != index)
            {
                index = skipped;
                continue;
            }

            if (char.IsLetter(text[index]) || text[index] == '_')
            {
                var start = index;
                while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] is '_' or '$' or '#'))
                    index++;
                yield return text[start..index];
                continue;
            }

            index++;
        }
    }

    private static int Skip(string text, int index, DatabaseKind kind)
    {
        var skipped = SkipLiteral(text, index, kind);
        return skipped != index ? skipped : index;
    }

    /// <summary>Pula string, identificador entre aspas ou comentário que começa em <paramref name="index"/>.</summary>
    private static int SkipLiteral(string text, int index, DatabaseKind kind)
    {
        var current = text[index];
        var next = index + 1 < text.Length ? text[index + 1] : '\0';
        if (current == '-' && next == '-')
            return IndexAfter(text, "\n", index + 2);

        if (current == '/' && next == '*')
            return IndexAfter(text, "*/", index + 2);

        if (kind == DatabaseKind.Oracle && current is 'q' or 'Q' && next == '\'' && index + 2 < text.Length && (index == 0 || !char.IsLetterOrDigit(text[index - 1])))
        {
            var close = text[index + 2] switch { '[' => ']', '{' => '}', '(' => ')', '<' => '>', var other => other };
            return IndexAfter(text, $"{close}'", index + 3);
        }

        if (current == '\'')
            return SkipQuoted(text, index, '\'');

        if (current == '"')
            return SkipQuoted(text, index, '"');

        if (kind == DatabaseKind.PostgreSql && current == '$' && DollarTag(text, index) is { } tag)
            return IndexAfter(text, tag, index + tag.Length);

        return index;
    }

    private static int SkipQuoted(string text, int index, char quote)
    {
        var position = index + 1;
        while (position < text.Length)
        {
            if (text[position] == quote)
            {
                if (position + 1 < text.Length && text[position + 1] == quote)
                {
                    position += 2;
                    continue;
                }

                return position + 1;
            }

            position++;
        }

        return text.Length;
    }

    private static string? DollarTag(string text, int index)
    {
        var position = index + 1;
        while (position < text.Length && (char.IsLetterOrDigit(text[position]) || text[position] == '_'))
            position++;

        if (position >= text.Length || text[position] != '$')
            return null;

        var tag = text[index..(position + 1)];
        return tag.Length > 2 && char.IsDigit(tag[1]) ? null : tag;
    }

    private static int IndexAfter(string text, string marker, int from)
    {
        var found = text.IndexOf(marker, from, StringComparison.Ordinal);
        return found < 0 ? text.Length : found + marker.Length;
    }

    private static int SkipBlank(string text, int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }

            if (index + 1 < text.Length && text[index] == '-' && text[index + 1] == '-')
            {
                index = IndexAfter(text, "\n", index + 2);
                continue;
            }

            if (index + 1 < text.Length && text[index] == '/' && text[index + 1] == '*')
            {
                index = IndexAfter(text, "*/", index + 2);
                continue;
            }

            break;
        }

        return index;
    }

    /// <summary>Começa um bloco PL/SQL: <c>BEGIN</c>, <c>DECLARE</c> ou <c>CREATE [OR REPLACE] PROCEDURE|PACKAGE|...</c>.</summary>
    private static bool IsPlSqlBlock(string text, int start)
    {
        var words = Words(text[start..Math.Min(text.Length, start + 200)], DatabaseKind.Oracle).Take(6).ToList();
        if (words.Count == 0)
            return false;

        if (PlSqlStarts.Contains(words[0]))
            return true;

        if (!words[0].Equals("CREATE", StringComparison.OrdinalIgnoreCase))
            return false;

        return words.Skip(1).SkipWhile(word => word is "OR" or "or" or "REPLACE" or "replace" or "EDITIONABLE" or "editionable" or "NONEDITIONABLE" or "noneditionable")
            .FirstOrDefault() is { } unit && PlSqlUnits.Contains(unit);
    }

    /// <summary>Fim do bloco: a linha com só <c>/</c>, ou o fim do texto.</summary>
    private static (int BlockEnd, int Next) FindSlashLine(string text, int start)
    {
        var index = start;
        while (index < text.Length)
        {
            var skipped = SkipLiteral(text, index, DatabaseKind.Oracle);
            if (skipped != index)
            {
                index = skipped;
                continue;
            }

            if (text[index] == '/' && (index == 0 || text[index - 1] == '\n') && LineIsOnlySlash(text, index))
            {
                var lineEnd = text.IndexOf('\n', index);
                return (index, lineEnd < 0 ? text.Length : lineEnd + 1);
            }

            index++;
        }

        return (text.Length, text.Length);
    }

    private static bool LineIsOnlySlash(string text, int index)
    {
        var lineEnd = text.IndexOf('\n', index);
        var rest = text[(index + 1)..(lineEnd < 0 ? text.Length : lineEnd)];
        return rest.Trim().Length == 0;
    }

    private static void Add(List<SqlStatement> statements, string text, int start, int end, bool keepSemicolon)
    {
        if (start >= end)
            return;

        var body = text[start..end].TrimEnd();
        if (!keepSemicolon)
            body = body.TrimEnd(';').TrimEnd();

        if (SkipBlank(body, 0) < body.Length)
            statements.Add(new SqlStatement(body, start, body.Length));
    }
}