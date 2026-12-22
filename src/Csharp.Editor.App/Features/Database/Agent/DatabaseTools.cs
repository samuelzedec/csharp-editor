using System.Globalization;
using System.Text;
using System.Text.Json;

using Csharp.Editor.Core.Data;
using Csharp.Editor.Protocol.Agent.Mcp;

namespace Csharp.Editor.App.Features.Database.Agent;

/// <summary>Conexões que o Claude pode ver, abertas ou não, sem host, usuário nem senha (ADR-0024).</summary>
internal sealed class ConnectionsTool(AgentDatabases databases) : IMcpTool
{
    public string Name => "db_connections";

    public string Description => "Lista as conexões de banco de dados da IDE que você pode usar, com o banco (Oracle ou PostgreSQL), se estão abertas, o schema padrão e se você pode ver só a estrutura ou também os dados. Use antes das outras ferramentas db_*.";

    public string InputSchema => """{"type":"object","properties":{}}""";

    public bool IsReadOnly => true;

    public async Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var connections = await databases.ConnectionsAsync(cancellationToken).ConfigureAwait(false);
        return new McpToolResult(Describe(connections));
    }

    internal static string Describe(IReadOnlyList<AgentConnection> connections)
    {
        if (connections.Count == 0)
            return "Não há conexão de banco que você possa ver. O usuário cria e conecta no painel Banco de dados.";

        var output = new StringBuilder("Conexões:");
        foreach (var connection in connections)
        {
            output.Append("\n- ").Append(connection.Name)
                .Append(" (").Append(connection.Profile.Kind == DatabaseKind.Oracle ? "Oracle" : "PostgreSQL").Append("): ")
                .Append(connection.Open is null ? "fechada" : "aberta");
            if (connection.Schema.Length > 0)
                output.Append(", schema padrão ").Append(connection.Schema);

            output.Append(connection.Profile.Claude == ClaudeAccess.StructureAndData ? ", estrutura e dados (db_query com aprovação)" : ", só estrutura");
        }

        if (connections.Any(connection => connection.Open is null))
            output.Append("\nConexão fechada não responde: peça ao usuário para conectar no painel Banco de dados.");

        return output.ToString();
    }
}

/// <summary>Procura tabelas, views e outros objetos pelo nome.</summary>
internal sealed class FindObjectsTool(AgentDatabases databases) : IMcpTool
{
    private const int Limit = 50;

    public string Name => "db_find_objects";

    public string Description => "Procura tabelas, views, funções e outros objetos de uma conexão pelo nome ou parte dele, sem diferenciar maiúsculas. Devolve schema, nome e tipo.";

    public string InputSchema =>
        """
        {
          "type": "object",
          "properties": {
            "connection": { "type": "string", "description": "Nome da conexão, como em db_connections." },
            "text": { "type": "string", "description": "Nome ou parte do nome." },
            "schema": { "type": "string", "description": "Só neste schema. Sem ele, em todos." }
          },
          "required": ["connection", "text"]
        }
        """;

    public bool IsReadOnly => true;

    public async Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (connection, problem) = await databases.FindAsync(arguments, needsData: false, cancellationToken).ConfigureAwait(false);
        if (connection?.Open is not { } open)
            return new McpToolResult(problem!, IsError: true);
        if (AgentArguments.String(arguments, "text") is not { Length: > 0 } text)
            return new McpToolResult("Informe o texto a procurar.", IsError: true);

        var found = await databases.Client.SearchAsync(open.ConnectionId, text, AgentArguments.String(arguments, "schema"), Limit, cancellationToken).ConfigureAwait(false);
        if (found.IsFailure)
            return new McpToolResult(found.Error.Message, IsError: true);

        var objects = found.Value!;
        if (objects.Count == 0)
            return new McpToolResult($"Nenhum objeto com \"{text}\" no nome.");

        var output = new StringBuilder().Append(objects.Count).Append(" objeto(s)").Append(objects.Count == Limit ? " (há mais: refine a busca)" : string.Empty).Append(':');
        foreach (var item in objects)
        {
            output.Append("\n- ").Append(item.Schema).Append('.').Append(item.Name).Append(" (").Append(DatabaseText.Kind(item.Kind)).Append(')');
            if (!item.IsValid)
                output.Append(", inválido");
        }

        return new McpToolResult(output.ToString());
    }
}

/// <summary>Colunas, chave primária, índices e chaves estrangeiras de uma tabela ou view.</summary>
internal sealed class DescribeTableTool(AgentDatabases databases) : IMcpTool
{
    public string Name => "db_describe_table";

    public string Description => "Descreve uma tabela ou view: colunas com tipo, nulidade, padrão e comentário, chave primária, índices, chaves estrangeiras (as dela e as que apontam para ela) e a estimativa de linhas. Use para escrever SQL ou mapear entidades sem adivinhar nomes.";

    public string InputSchema =>
        """
        {
          "type": "object",
          "properties": {
            "connection": { "type": "string", "description": "Nome da conexão, como em db_connections." },
            "table": { "type": "string", "description": "Nome da tabela, ou schema.tabela." }
          },
          "required": ["connection", "table"]
        }
        """;

    public bool IsReadOnly => true;

    public async Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (connection, problem) = await databases.FindAsync(arguments, needsData: false, cancellationToken).ConfigureAwait(false);
        if (connection?.Open is not { } open)
            return new McpToolResult(problem!, IsError: true);
        if (AgentArguments.String(arguments, "table") is not { Length: > 0 } table)
            return new McpToolResult("Informe a tabela.", IsError: true);

        var (schema, name) = DatabaseText.Split(table, connection.Schema);
        var details = await databases.Client.TableAsync(open.ConnectionId, schema, name, cancellationToken).ConfigureAwait(false);
        if (details.IsFailure && DatabaseText.Stored(schema, name, open.Profile.Kind) is var (storedSchema, storedName) && (storedSchema, storedName) != (schema, name))
            details = await databases.Client.TableAsync(open.ConnectionId, storedSchema, storedName, cancellationToken).ConfigureAwait(false);

        return details.IsSuccess
            ? new McpToolResult(DatabaseText.Describe(details.Value!))
            : new McpToolResult($"{details.Error.Message} Procure o nome certo com db_find_objects.", IsError: true);
    }
}

/// <summary>Plano de execução sem executar a instrução (ADR-0024).</summary>
internal sealed class ExplainTool(AgentDatabases databases) : IMcpTool
{
    public string Name => "db_explain";

    public string Description => "Mostra o plano de execução de uma instrução SQL sem executá-la (EXPLAIN PLAN no Oracle, EXPLAIN sem ANALYZE no PostgreSQL): operações, objetos, custo, linhas estimadas e pontos de atenção, como leitura completa de tabela grande. Use para avaliar índices e desempenho.";

    public string InputSchema =>
        """
        {
          "type": "object",
          "properties": {
            "connection": { "type": "string", "description": "Nome da conexão, como em db_connections." },
            "sql": { "type": "string", "description": "Uma instrução SQL." }
          },
          "required": ["connection", "sql"]
        }
        """;

    public bool IsReadOnly => true;

    public async Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (connection, problem) = await databases.FindAsync(arguments, needsData: false, cancellationToken).ConfigureAwait(false);
        if (connection?.Open is not { } open)
            return new McpToolResult(problem!, IsError: true);
        if (AgentArguments.String(arguments, "sql") is not { Length: > 0 } sql)
            return new McpToolResult("Informe a instrução.", IsError: true);

        var plan = await databases.Client.ExplainAsync(open.ConnectionId, sql, cancellationToken).ConfigureAwait(false);
        return plan.IsSuccess ? new McpToolResult(DatabaseText.Describe(plan.Value!)) : new McpToolResult(plan.Error.Message, IsError: true);
    }
}

/// <summary>
/// Consulta com dados (ADR-0024): só em conexão com "estrutura e dados", cada uma aprovada no chat. O servidor garante a
/// leitura: recusa escrita, roda em transação <c>READ ONLY</c> desfeita em seguida e devolve até 50 linhas.
/// </summary>
internal sealed class QueryTool(AgentDatabases databases) : IMcpTool
{
    internal const int MaxValueChars = 200;

    public string Name => "db_query";

    public string Description => "Roda uma consulta SQL de leitura (SELECT ou WITH) e devolve até 50 linhas, com valores longos cortados. Só funciona em conexões que deixam você ver os dados, e o usuário aprova cada consulta. Nunca altera o banco: escrita é recusada. Prefira db_describe_table e db_explain quando a estrutura bastar.";

    public string InputSchema =>
        """
        {
          "type": "object",
          "properties": {
            "connection": { "type": "string", "description": "Nome da conexão, como em db_connections." },
            "sql": { "type": "string", "description": "Uma instrução de leitura." },
            "maxRows": { "type": "integer", "description": "Linhas a devolver, de 1 a 50. Padrão 50." }
          },
          "required": ["connection", "sql"]
        }
        """;

    public bool IsReadOnly => false;

    public async Task<McpToolResult> CallAsync(JsonElement arguments, CancellationToken cancellationToken)
    {
        var (connection, problem) = await databases.FindAsync(arguments, needsData: true, cancellationToken).ConfigureAwait(false);
        if (connection?.Open is not { } open)
            return new McpToolResult(problem!, IsError: true);
        if (AgentArguments.String(arguments, "sql") is not { Length: > 0 } sql)
            return new McpToolResult("Informe a consulta.", IsError: true);

        var rows = AgentArguments.Integer(arguments, "maxRows") ?? 50;
        var page = await databases.Client.InspectAsync(open.ConnectionId, sql, rows, cancellationToken).ConfigureAwait(false);
        return page.IsSuccess ? new McpToolResult(DatabaseText.Describe(page.Value!)) : new McpToolResult(page.Error.Message, IsError: true);
    }
}

/// <summary>O texto que as ferramentas devolvem ao Claude: compacto, legível e sem segredo.</summary>
internal static class DatabaseText
{
    public static string Kind(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => "tabela",
        ObjectKind.View => "view",
        ObjectKind.MaterializedView => "view materializada",
        ObjectKind.Sequence => "sequence",
        ObjectKind.Function => "função",
        ObjectKind.Procedure => "procedure",
        ObjectKind.Package => "package",
        ObjectKind.Trigger => "trigger",
        ObjectKind.Synonym => "sinônimo",
        ObjectKind.Type => "tipo",
        _ => kind.ToString().ToLowerInvariant(),
    };

    public static (string Schema, string Name) Split(string table, string defaultSchema)
    {
        var dot = table.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 ? (Unquote(table[..dot]), Unquote(table[(dot + 1)..])) : (defaultSchema, Unquote(table));
    }

    private static string Unquote(string name)
    {
        var trimmed = name.Trim();
        return trimmed is ['"', .., '"'] ? trimmed[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal) : trimmed;
    }

    /// <summary>Como o banco guarda um nome sem aspas: maiúsculo no Oracle, minúsculo no PostgreSQL.</summary>
    public static (string Schema, string Name) Stored(string schema, string name, DatabaseKind kind) => kind == DatabaseKind.Oracle
        ? (schema.ToUpperInvariant(), name.ToUpperInvariant())
        : (schema.ToLowerInvariant(), name.ToLowerInvariant());

    public static string Describe(TableDetails details)
    {
        var output = new StringBuilder().Append(Kind(details.Table.Kind)).Append(' ').Append(details.Table.Schema).Append('.').Append(details.Table.Name);
        if (details.EstimatedRows is { } rows)
            output.Append(", cerca de ").Append(rows.ToString(CultureInfo.InvariantCulture)).Append(" linhas");
        if (!string.IsNullOrWhiteSpace(details.Comment))
            output.Append("\nComentário: ").Append(details.Comment);

        output.Append("\nColunas:");
        foreach (var column in details.Columns.OrderBy(column => column.Position))
        {
            output.Append("\n- ").Append(column.Name).Append(' ').Append(column.DataType).Append(column.IsNullable ? string.Empty : " NOT NULL");
            if (column.IsPrimaryKey)
                output.Append(" (chave primária)");
            if (!string.IsNullOrWhiteSpace(column.Default))
                output.Append(" padrão ").Append(column.Default.Trim());
            if (!string.IsNullOrWhiteSpace(column.Comment))
                output.Append(": ").Append(column.Comment);
        }

        if (details.Indexes.Count > 0)
        {
            output.Append("\nÍndices:");
            foreach (var index in details.Indexes)
                output.Append("\n- ").Append(index.Name).Append(index.IsUnique ? " único" : string.Empty).Append(" (").Append(string.Join(", ", index.Columns)).Append(')');
        }

        if (details.Outgoing.Count > 0)
        {
            output.Append("\nChaves estrangeiras:");
            foreach (var key in details.Outgoing)
                output.Append("\n- (").Append(string.Join(", ", key.Columns)).Append(") → ").Append(key.ReferencedSchema).Append('.').Append(key.ReferencedTable)
                    .Append(" (").Append(string.Join(", ", key.ReferencedColumns)).Append(')').Append(key.OnDelete is { } onDelete ? $" ON DELETE {onDelete}" : string.Empty);
        }

        if (details.Incoming.Count > 0)
        {
            output.Append("\nReferenciada por:");
            foreach (var key in details.Incoming)
                output.Append("\n- ").Append(key.Schema).Append('.').Append(key.Table).Append(" (").Append(string.Join(", ", key.Columns)).Append(')');
        }

        return output.ToString();
    }

    public static string Describe(ExecutionPlan plan)
    {
        var output = new StringBuilder("Plano (estimado, a instrução não foi executada):");
        Append(output, plan.Root, 0);
        if (plan.Warnings.Count > 0)
        {
            output.Append("\nPontos de atenção:");
            foreach (var warning in plan.Warnings)
                output.Append("\n- passo ").Append(warning.NodeId).Append(": ").Append(warning.Message);
        }

        return output.ToString();
    }

    private static void Append(StringBuilder output, PlanNode node, int depth)
    {
        output.Append('\n').Append(' ', depth * 2).Append(node.Id).Append(". ").Append(node.Operation);
        if (node.Target is { Length: > 0 } target)
            output.Append(' ').Append(target);
        if (node.Cost is { } cost)
            output.Append(", custo ").Append(cost.ToString("0.##", CultureInfo.InvariantCulture));
        if (node.Rows is { } rows)
            output.Append(", linhas ").Append(rows.ToString("0.##", CultureInfo.InvariantCulture));
        if (node.Detail is { Length: > 0 } detail)
            output.Append(" [").Append(detail.ReplaceLineEndings(" ")).Append(']');

        foreach (var child in node.Children)
            Append(output, child, depth + 1);
    }

    /// <summary>Linhas separadas por tabulação, com <c>NULL</c> explícito e cada valor cortado em <see cref="QueryTool.MaxValueChars"/>.</summary>
    public static string Describe(Protocol.Data.TablePage page)
    {
        var rows = page.Page.Rows;
        var cut = page.Page.Truncated.Select(cell => (cell.Row, cell.Column)).ToHashSet();
        var output = new StringBuilder().Append(rows.Count).Append(rows.Count == 1 ? " linha" : " linhas")
            .Append(page.Page.HasMore ? " (há mais; só estas foram lidas)" : string.Empty).Append(":\n")
            .AppendJoin('\t', page.Columns.Select(column => column.Name));
        for (var row = 0; row < rows.Count; row++)
        {
            output.Append('\n');
            for (var column = 0; column < rows[row].Length; column++)
            {
                if (column > 0)
                    output.Append('\t');

                output.Append(Value(rows[row][column], cut.Contains((row, column))));
            }
        }

        return output.ToString();
    }

    private static string Value(string? value, bool isCut)
    {
        if (value is null)
            return "NULL";

        var flat = value.ReplaceLineEndings(" ").Replace('\t', ' ');
        return flat.Length > QueryTool.MaxValueChars ? string.Concat(flat.AsSpan(0, QueryTool.MaxValueChars), "…") : isCut ? flat + "…" : flat;
    }
}